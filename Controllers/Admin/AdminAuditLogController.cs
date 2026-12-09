using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 5.6: Member/AuditLogReport.aspx ("Change Report", menu ChangeReport 30) and the legacy AuditLogReportingController. The legacy API methods had no menu check
/// (the page checked the menu on open and the page's buttons used the role flags): here the report and the lists need Read, approve and add-comment need Create or Update.
/// Company, database and user name come from the token (the legacy took them from the session).
/// </summary>
[ApiController]
[Route("api/admin/audit-log-report")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminAuditLogController : ControllerBase, IActionFilter
{
    private readonly AuditLogReportService _audit;
    private readonly ReportFoundationService _foundation;
    private readonly PermissionService _permissions;
    public AdminAuditLogController(AuditLogReportService audit, ReportFoundationService foundation, PermissionService permissions) { _audit = audit; _foundation = foundation; _permissions = permissions; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private int ProfileId => int.TryParse(User.FindFirstValue("companyProfileId"), out var id) ? id : 0;
    private string UserName => User.FindFirstValue("name") ?? "";

    private async Task<CompanyInformationModel> CompanyAsync(CancellationToken ct) =>
        await _foundation.GetCompanyAsync(Domain, User.FindFirstValue("companyCode") ?? "", ProfileId, ct) ?? throw new InvalidOperationException("Company not found.");

    private static bool ValidType(string? t) => t is "A" or "M";
    private static readonly object BadType = new { message = "eventType must be A (new employees) or M (changed employees)." };

    public record CommentRequest(string EventType, string? IncomeYear, string? Month, string? Comment);
    public record AuditLogRequest(string EventType, string? IncomeYear, string? Month);

    /// <summary>GetIncomeYearList.</summary>
    [HttpGet("income-years"), HasPermission(WebEventValue.ChangeReport, Operation.Read)]
    public async Task<IActionResult> IncomeYears(CancellationToken ct) => Ok(await _foundation.IncomeYearsAsync(Domain, (await CompanyAsync(ct)).CompanyCode, ct) ?? []);

    /// <summary>GetIncomeYearMonthList: the month names (the report parameters use the name, e.g. "June").</summary>
    [HttpGet("months"), HasPermission(WebEventValue.ChangeReport, Operation.Read)]
    public async Task<IActionResult> Months(CancellationToken ct) => Ok(await _audit.MonthsAsync(Domain, ct));

    /// <summary>GetAccessInfoAuditLogReporting: the role's flags of this menu (the page enabled Approve / Add Comments by Create or Update).</summary>
    [HttpGet("access-info")]
    public async Task<IActionResult> AccessInfo(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(UserName)) return Unauthorized();
        var roleId = await _permissions.GetRoleIdAsync(UserName, ProfileId, ct);
        var menu = roleId is null ? null : (await _permissions.GetMenusAsync(roleId.Value, ct)).FirstOrDefault(m => m.MenuId == WebEventValue.ChangeReport);
        return Ok(new { menuSelect = menu?.Active ?? false, createSelect = menu?.CanCreate ?? false, updateSelect = menu?.CanUpdate ?? false, deleteSelect = menu?.CanDelete ?? false });
    }

    /// <summary>
    /// GetReportingData (eventType A = new employees, M = changed employees; the legacy ReportFor "B" is not used by the server). 200 { status, approved, message, ... }:
    /// status "ok" (rows), "noRecord", or "awaitingApproval" (the month is the company's current month: no rows, only the message).
    /// 400 for an event type other than A / M or a month name / income year the legacy would have crashed on.
    /// </summary>
    [HttpGet("report"), HasPermission(WebEventValue.ChangeReport, Operation.Read)]
    public async Task<IActionResult> Report([FromQuery] string eventType, [FromQuery] string incomeYear, [FromQuery] string month, CancellationToken ct)
    {
        if (!ValidType(eventType)) return BadRequest(BadType);
        var company = await CompanyAsync(ct);
        try { return Ok(await _audit.BuildAsync(Domain, company.CompanyCode, company.IncomeYearStartMonth, company.CurrentMonth, eventType, incomeYear, month, ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>ArchiveAuditLog (the Approve button). 200 { approved: true }; 400 { message } when no row was copied ("Report Archive failed.") or on an error ("ERROR: ...").</summary>
    [HttpPost("approve"), HasPermission(WebEventValue.ChangeReport, Operation.Save)]
    public async Task<IActionResult> Approve([FromBody] AuditLogRequest request, CancellationToken ct)
    {
        if (!ValidType(request.EventType)) return BadRequest(BadType);
        var company = await CompanyAsync(ct);
        try
        {
            return await _audit.ApproveAsync(Domain, company.CompanyCode, company.IncomeYearStartMonth, request.EventType, request.IncomeYear ?? "", request.Month ?? "", ct)
                ? Ok(new { approved = true }) : BadRequest(new { message = "Report Archive failed." });
        }
        catch (Exception ex) { return BadRequest(new { message = "ERROR: " + ex.Message }); }
    }

    /// <summary>GetComments: the comments of the month and event type; status = the current user wrote it.</summary>
    [HttpGet("comments"), HasPermission(WebEventValue.ChangeReport, Operation.Read)]
    public async Task<IActionResult> Comments([FromQuery] string eventType, [FromQuery] string incomeYear, [FromQuery] string month, CancellationToken ct)
    {
        if (!ValidType(eventType)) return BadRequest(BadType);
        var company = await CompanyAsync(ct);
        try { return Ok(await _audit.CommentsAsync(Domain, company.CompanyCode, company.IncomeYearStartMonth, incomeYear, month, eventType, UserName, ct)); }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>AddComments. 200 { saved: true }; 400 { message } ("Failed" when nothing was inserted, "ERROR: ..." on an error).</summary>
    [HttpPost("comments"), HasPermission(WebEventValue.ChangeReport, Operation.Save)]
    public async Task<IActionResult> AddComment([FromBody] CommentRequest request, CancellationToken ct)
    {
        if (!ValidType(request.EventType)) return BadRequest(BadType);
        var company = await CompanyAsync(ct);
        try
        {
            return await _audit.AddCommentAsync(Domain, company.CompanyCode, company.IncomeYearStartMonth, request.IncomeYear ?? "", request.Month ?? "", request.Comment, request.EventType, UserName, ct)
                ? Ok(new { saved = true }) : BadRequest(new { message = "Failed" });
        }
        catch (Exception ex) { return BadRequest(new { message = "ERROR: " + ex.Message }); }
    }
}
