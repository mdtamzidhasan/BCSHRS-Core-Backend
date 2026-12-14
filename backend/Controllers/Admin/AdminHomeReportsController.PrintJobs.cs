using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// L9 (owner decisions 2026-12-14): the scope PDF prints ("Print" with All / Department / Costcenter / Category). Up to <c>PrintJobs:InstantMaxEmployees</c> (100; payslip 20 by <c>PrintJobs:InstantMaxByKind</c>) employees the PDF comes at once,
/// exactly as before; a bigger print answers <b>202</b> { jobId, status, done, total, position … } and is made in the background (one job at a time, no rate limit). The page then asks
/// <c>GET print-jobs/{id}</c> ("Preparing… 640/2488") and downloads <c>GET print-jobs/{id}/file</c>. The PDF is the same either way: the same pages, made by the same code.
/// Owner-approved deviation from the legacy (the legacy always printed at once).
/// </summary>
public partial class AdminHomeReportsController
{
    private PrintJobOwner Owner => new(User.FindFirstValue("name") ?? "", Domain, User.FindFirstValue("companyCode") ?? "", ProfileId);

    /// <summary>
    /// The one place every scope PDF print goes through: <paramref name="page"/> makes the page of one item with the services it is given (the request's for an instant print, the job's own scope
    /// for a background job - never the controller's fields), <paramref name="pdf"/> makes the file from all pages.
    /// </summary>
    private async Task<IActionResult> ScopePdfAsync<TItem, TPage>(string kind, int webEventId, IReadOnlyList<TItem> items, string fileName,
        Func<IServiceProvider, TItem, CancellationToken, Task<TPage>> page, Func<List<TPage>, byte[]> pdf, CancellationToken ct)
    {
        var jobs = HttpContext.RequestServices.GetService<PrintJobService>();
        if (jobs is null || items.Count <= jobs.InstantMaxFor(kind))
        {
            var pages = new List<TPage>(items.Count);
            foreach (var item in items) pages.Add(await page(HttpContext.RequestServices, item, ct));
            return File(pdf(pages), "application/pdf", fileName);
        }

        var list = items.ToList();                               // a copy: the job runs after this request has ended
        var job = jobs.Enqueue(Owner, kind, webEventId, fileName, list.Count, async (services, done, token) =>
        {
            var pages = new List<TPage>(list.Count);
            foreach (var item in list)
            {
                token.ThrowIfCancellationRequested();
                pages.Add(await page(services, item, token));
                done();
            }
            return pdf(pages);
        });
        return StatusCode(StatusCodes.Status202Accepted, Describe(jobs, job));
    }

    private static object Describe(PrintJobService jobs, PrintJob job) => new
    {
        jobId = job.Id, kind = job.Kind, status = job.State.ToString(), done = job.Done, total = job.Total, position = jobs.Position(job),
        fileName = job.FileName, bytes = job.Bytes, pages = job.Pages, error = job.Error,
        createdAt = DateTime.SpecifyKind(job.CreatedAt, DateTimeKind.Utc), finishedAt = job.FinishedAt is { } f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : (DateTime?)null,
        expiresAt = jobs.ExpiresAt(job) is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : (DateTime?)null,
    };

    /// <summary>My print jobs (newest first): waiting, running, ready to download (kept 1 day), failed. Another admin's jobs are never listed.</summary>
    [HttpGet("print-jobs"), NoActivityLog]
    public IActionResult PrintJobs([FromServices] PrintJobService jobs) => Ok(jobs.Mine(Owner).Select(j => Describe(jobs, j)));

    /// <summary>The state of one of my jobs: Queued (position), Running (done / total), Building (making the file), Ready, Failed (error), Cancelled. 404 when unknown, someone else's, or gone after a restart.</summary>
    [HttpGet("print-jobs/{id:guid}"), NoActivityLog]
    public IActionResult PrintJob(Guid id, [FromServices] PrintJobService jobs) =>
        jobs.Find(id, Owner) is { } job ? Ok(Describe(jobs, job)) : NotFound(new { message = "This print is not available any more. Please print again." });

    /// <summary>The PDF of a ready job (owner only; the report permission is checked again now). Logged as a data access (L7) with the pages and bytes.</summary>
    [HttpGet("print-jobs/{id:guid}/file")]
    public async Task<IActionResult> PrintJobFile(Guid id, [FromServices] PrintJobService jobs, CancellationToken ct)
    {
        if (jobs.Find(id, Owner) is not { } job) return NotFound(new { message = "This print is not available any more. Please print again." });
        if (!await CanReadReportAsync(job.WebEventId, ct)) return StatusCode(403, new { message = "You no longer have the permission to read this report." });
        HttpContext.ActivityCount(job.Total);
        var bytes = await jobs.ReadAsync(job, ct);
        return bytes is null ? Conflict(new { message = job.State == PrintJobState.Failed ? job.Error : "The file is not ready yet." }) : File(bytes, "application/pdf", job.FileName);
    }

    /// <summary>Cancel a waiting / running job, or delete a finished one and its file now.</summary>
    [HttpDelete("print-jobs/{id:guid}")]
    public IActionResult DeletePrintJob(Guid id, [FromServices] PrintJobService jobs)
    {
        if (jobs.Find(id, Owner) is not { } job) return NotFound(new { message = "This print is not available any more." });
        jobs.Remove(job);
        return Ok(new { deleted = true });
    }
}
