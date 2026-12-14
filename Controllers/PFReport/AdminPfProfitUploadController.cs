using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.PFReport;

/// <summary>
/// Step 9.3: PFReport/ProfitUpload.aspx (menu Profit Upload, 53). The legacy page checked only the session; here the menu flags: Read for the lists and the preview, Create or Update to save. Desktop users only.
/// </summary>
[ApiController]
[Route("api/admin/pf-profit-upload")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminPfProfitUploadController : ControllerBase, IActionFilter
{
    private readonly PfProfitUploadService _profit;
    private readonly PfBalanceUploadService _balance;
    public AdminPfProfitUploadController(PfProfitUploadService profit, PfBalanceUploadService balance) { _profit = profit; _balance = balance; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private string Company => User.FindFirstValue("companyCode") ?? "";

    public record SaveRow(string? Code, decimal Amount);
    public record SaveBody(string? Item, string? PfYear, int Month, List<SaveRow>? Rows);

    /// <summary>Page_Load: { items, months: [{ value, text }], pfYears }.</summary>
    [HttpGet, HasPermission(WebEventValue.ProfitUpload, Operation.Read)]
    public async Task<IActionResult> Lists(CancellationToken ct) => Ok(new
    {
        items = PfProfitUploadService.Items,
        months = (await _profit.MonthsAsync(Domain, ct)).Select(m => new { value = m.Value, text = m.Text }),
        pfYears = await _balance.PfYearsAsync(Domain, Company, ct),
    });

    /// <summary>"ReadStart": the same multipart form and answer as the PF balance upload.</summary>
    [HttpPost("read"), HasPermission(WebEventValue.ProfitUpload, Operation.Read), RequestSizeLimit(PfBalanceUploadService.MaxFileBytes + 1024 * 1024), NoActivityLog]   // preview only
    public async Task<IActionResult> Read([FromForm] IFormFile? file, [FromForm] string? worksheet, [FromForm] string? empCol, [FromForm] string? valueCol, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { message = "Select a excel file to read." });
        if (file.Length > PfBalanceUploadService.MaxFileBytes) return BadRequest(new { message = "The file is too large (10 MB at most)." });
        await using var stream = file.OpenReadStream();
        var (rows, message) = await _balance.ReadAsync(Domain, Company, stream, file.FileName, worksheet ?? "", empCol ?? "", valueCol ?? "", ct);
        return message is null ? Ok(new { rows = rows.Select(r => new { code = r.Code, name = r.Name, designation = r.Designation, amount = r.Amount, valid = r.Valid }) }) : BadRequest(new { message });
    }

    /// <summary>"Save": 200 { message: "save successfully.", saved, errors }; 400 for an unknown item, a PF year the company does not have, a month outside 1 - 12, or no rows.</summary>
    [HttpPost("save"), HasPermission(WebEventValue.ProfitUpload, Operation.Save)]
    public async Task<IActionResult> Save([FromBody] SaveBody body, CancellationToken ct)
    {
        if (body.Item is null || !PfProfitUploadService.Items.Contains(body.Item)) return BadRequest(new { message = "Select an item." });
        if (body.PfYear is null || !(await _balance.PfYearsAsync(Domain, Company, ct)).Contains(body.PfYear)) return BadRequest(new { message = "Select a PF year." });
        var month = (await _profit.MonthsAsync(Domain, ct)).FirstOrDefault(m => m.Value == body.Month);
        if (month is null) return BadRequest(new { message = "Select a month." });
        var rows = (body.Rows ?? []).Where(r => !string.IsNullOrEmpty(r.Code)).Select(r => (r.Code!, r.Amount)).ToList();
        if (rows.Count == 0) return BadRequest(new { message = "Read a file first." });
        var (saved, errors) = await _profit.SaveAsync(Domain, Company, body.Item, body.PfYear, month.Value, month.Text, rows, ct);
        return Ok(new { message = "save successfully.", saved, errors });
    }
}
