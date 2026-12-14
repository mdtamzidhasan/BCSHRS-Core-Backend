using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.PFReport;

/// <summary>
/// Step 9.2: PFReport/UploadPFBalanceUI.aspx. The menus "Upload PF Data" (50) and "PF Balance Upload" (52) open the same page; the legacy page checked only the session. Here a role needs the flag of EITHER
/// menu: Read for the lists and the preview, Create or Update to save. Desktop users only.
/// </summary>
[ApiController]
[Route("api/admin/pf-balance-upload")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminPfBalanceUploadController : ControllerBase, IActionFilter
{
    private readonly PfBalanceUploadService _upload;
    private readonly IAuthorizationService _authorization;
    public AdminPfBalanceUploadController(PfBalanceUploadService upload, IAuthorizationService authorization) { _upload = upload; _authorization = authorization; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private string Company => User.FindFirstValue("companyCode") ?? "";

    private async Task<bool> AllowedAsync(Operation operation)
    {
        foreach (var menu in new[] { WebEventValue.UploadPfData, WebEventValue.PfBalanceUploadMenu })
            if ((await _authorization.AuthorizeAsync(User, null, $"{HasPermissionAttribute.Prefix}{menu}:{operation}")).Succeeded) return true;
        return false;
    }

    public record SaveRow(string? Code, decimal Amount);
    public record SaveBody(string? Item, string? PfYear, List<SaveRow>? Rows);

    /// <summary>Page_Load: { items: the PF balance items, pfYears: the company's PF years }.</summary>
    [HttpGet]
    public async Task<IActionResult> Lists(CancellationToken ct)
    {
        if (!await AllowedAsync(Operation.Read)) return Forbid();
        return Ok(new { items = PfBalanceUploadService.Items, pfYears = await _upload.PfYearsAsync(Domain, Company, ct) });
    }

    /// <summary>"ReadStart": multipart form (file, worksheet, empCol, valueCol) -> { rows: [{ code, name, designation, amount, valid }] } or 400 { message } (the legacy alert text).</summary>
    [HttpPost("read"), RequestSizeLimit(PfBalanceUploadService.MaxFileBytes + 1024 * 1024), NoActivityLog]   // preview only, nothing is saved
    public async Task<IActionResult> Read([FromForm] IFormFile? file, [FromForm] string? worksheet, [FromForm] string? empCol, [FromForm] string? valueCol, CancellationToken ct)
    {
        if (!await AllowedAsync(Operation.Read)) return Forbid();
        if (file is null || file.Length == 0) return BadRequest(new { message = "Select a excel file to read." });
        if (file.Length > PfBalanceUploadService.MaxFileBytes) return BadRequest(new { message = "The file is too large (10 MB at most)." });
        await using var stream = file.OpenReadStream();
        var (rows, message) = await _upload.ReadAsync(Domain, Company, stream, file.FileName, worksheet ?? "", empCol ?? "", valueCol ?? "", ct);
        return message is null ? Ok(new { rows = rows.Select(r => new { code = r.Code, name = r.Name, designation = r.Designation, amount = r.Amount, valid = r.Valid }) }) : BadRequest(new { message });
    }

    /// <summary>
    /// "Save": 200 { message: "save successfully.", saved, errors } - like the legacy, a row that fails is reported and the others are still saved; 400 for an unknown item, a PF year the company does not have, or no rows.
    /// </summary>
    [HttpPost("save")]
    public async Task<IActionResult> Save([FromBody] SaveBody body, CancellationToken ct)
    {
        if (!await AllowedAsync(Operation.Save)) return Forbid();
        if (body.Item is null || !PfBalanceUploadService.Items.Contains(body.Item)) return BadRequest(new { message = "Select an item." });
        if (body.PfYear is null || !(await _upload.PfYearsAsync(Domain, Company, ct)).Contains(body.PfYear)) return BadRequest(new { message = "Select a PF year." });
        var rows = (body.Rows ?? []).Where(r => !string.IsNullOrEmpty(r.Code)).Select(r => (r.Code!, r.Amount)).ToList();
        if (rows.Count == 0) return BadRequest(new { message = "Read a file first." });
        var (saved, errors) = await _upload.SaveAsync(Domain, Company, body.Item, body.PfYear, rows, ct);
        return Ok(new { message = "save successfully.", saved, errors });
    }
}
