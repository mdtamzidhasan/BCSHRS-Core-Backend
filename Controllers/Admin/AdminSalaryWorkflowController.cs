using System.Data;
using System.Globalization;
using System.Security.Claims;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 6: the salary workflow pages (Member/SalarySheetCreatorReview, SalarySheetReview, SalarySheetApproverView). The pages are opened from the report selection page, which sent
/// the period through the session after CalculateLimit; here the period is a request parameter and CalculateLimit is applied again. A page needs the CanRead flag of its
/// report event (SalaryCreation 24 / SalaryReviewer 25 / SalaryApprover 26); the legacy WebMethods themselves checked only the session, the API checks the event too.
/// </summary>
[ApiController]
[Route("api/admin/salary-workflow")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminSalaryWorkflowController : ControllerBase, IActionFilter
{
    public const string NoPermission = "Sorry, You have not enough permission to read details information.";
    public const string NoData = "No Data found for Approve";

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private readonly ReportFoundationService _foundation;
    private readonly PermissionService _permissions;
    private readonly IdpDbContext _db;
    private readonly SalaryWorkflowService _workflow;

    public AdminSalaryWorkflowController(ReportFoundationService foundation, PermissionService permissions, IdpDbContext db, SalaryWorkflowService workflow)
    { _foundation = foundation; _permissions = permissions; _db = db; _workflow = workflow; }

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

    /// <summary>
    /// WebEventManager.GetRoleWebEvent(roleId, event): null = the role has no row for the event; otherwise its CanRead. (The legacy pages: no row → the "not enough permission"
    /// text, a row without CanRead → "No Data found for Approve", both as an empty page; here both are 403 with that text.)
    /// </summary>
    private async Task<IActionResult?> GateAsync(int webEventId, CancellationToken ct)
    {
        var roleId = UserName.Length == 0 ? null : await _permissions.GetRoleIdAsync(UserName, ProfileId, ct);
        if (roleId is null) return StatusCode(403, new { message = NoPermission });
        var canRead = await _db.Database.SqlQueryRaw<int>(
            "SELECT CAST(CanRead AS int) AS Value FROM dbo.RoleWebEvents WHERE RoleId = {0} AND WebEventId = {1} AND Module = 'BCSHRS'", roleId.Value, webEventId).ToListAsync(ct);
        if (canRead.Count == 0) return StatusCode(403, new { message = NoPermission });
        if (canRead[0] == 0) return StatusCode(403, new { message = NoData });
        return null;
    }

    /// <summary>The selection page's CalculateLimit for the typed period (all three buttons applied it); null when the company has no salary log (the legacy failed).</summary>
    private async Task<(CompanyInformationModel Company, DateTime Start, DateTime End)?> LimitedPeriodAsync(string from, string to, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var current = await _foundation.CurrentMonthAsync(Domain, company.CompanyCode, ct);
        if (current is null) return null;
        var (start, end) = ReportPeriod.CalculateLimit(ReportPeriod.Parse(from), ReportPeriod.Parse(to), ReportPeriod.Current(current.AbsoluteMonth).CurrentDate, company.NoofMonth);
        return (company, start, end);
    }

    // ---- 6.1 Salary Creation: SalarySheetCreatorReview.aspx -----------------------------------------------------------------------------------------

    /// <summary>
    /// Page_Load of SalarySheetCreatorReview ("Salary Sheet Summary For Request"). Report event SalaryCreation (24), CanRead. 200 { companyName, periodFrom, periodTo, payrollStatus,
    /// rows [ { currency, employeeCount, amount } ], message }. The payroll month is the month of the period start; the page needs a TT_PAYROLL_HISTORY row "Create" / not requested yet,
    /// otherwise the legacy printed the text "Sorry, You have not enough permission to read details information." (a misleading text, kept) with no rows.
    /// </summary>
    [HttpGet("creation")]
    public Task<IActionResult> Creation([FromQuery] string from, [FromQuery] string to, CancellationToken ct) =>
        SummaryPageAsync(WebEventValue.SalaryCreation, "Create", false, from, to, ct);

    /// <summary>The Page_Load all three pages share: event gate, CalculateLimit period, the payroll row of the start month in the page's state, the per-currency summary.</summary>
    private async Task<IActionResult> SummaryPageAsync(int webEventId, string payrollStatus, bool status, string from, string to, CancellationToken ct, string? fallbackPayrollStatus = null)
    {
        if (await GateAsync(webEventId, ct) is { } denied) return denied;
        var period = await LimitedPeriodAsync(from, to, ct);
        if (period is null) return NotFound(new { message = "No salary has been processed yet." });
        var (company, start, end) = period.Value;
        string periodFrom = start.ToString("MMMM, yyyy", Us), periodTo = end.ToString("MMMM, yyyy", Us);

        var history = await _workflow.GetHistoryAsync(Domain, company.CompanyCode, start.Year * 100 + start.Month, payrollStatus, status, ct);
        if (history is null && fallbackPayrollStatus is not null) history = await _workflow.GetHistoryAsync(Domain, company.CompanyCode, start.Year * 100 + start.Month, fallbackPayrollStatus, status, ct);
        if (history is null) return Ok(new { companyName = company.CompanyName, periodFrom, periodTo, payrollStatus = (string?)null, rows = Array.Empty<CurrencySummary>(), message = NoPermission });

        var rows = await _workflow.SummaryAsync(Domain, company.CompanyCode, start.Year * 100 + start.Month, end.Year * 100 + end.Month, ct);
        return Ok(new { companyName = company.CompanyName, periodFrom, periodTo, payrollStatus = history.PayrollStatus, rows, message = rows.Count == 0 ? NoData : (string?)null });
    }

    public record CreationRequest(string From, string To, string? Remarks);

    /// <summary>
    /// ApplyforReview: the "Request" button. Report event SalaryCreation (24). The text goes through the page's script check (a dangerous tag is refused with the page's own message)
    /// and is HTML-encoded in the mail. 200 { requested: true }; 404 no payroll pending for the month; 409 the row was changed by someone else; 500 when the mail could not be sent
    /// (nothing is saved then), with the text of the page's error dialog.
    /// </summary>
    [HttpPost("creation/request")]
    public async Task<IActionResult> RequestReview([FromBody] CreationRequest request, CancellationToken ct)
    {
        if (await GateAsync(WebEventValue.SalaryCreation, ct) is { } denied) return denied;
        var remarks = request.Remarks ?? "";
        if (remarks.Length > 1000) return BadRequest(new { message = "The comment is too long (1000 characters at most)." });
        if (LegacyPassword.CheckScript(remarks) != remarks) return BadRequest(new { message = "Great, you entered script." });

        var period = await LimitedPeriodAsync(request.From, request.To, ct);
        if (period is null) return NotFound(new { message = "No salary has been processed yet." });
        var (company, start, _) = period.Value;
        try
        {
            var status = await _workflow.RequestReviewAsync(Domain, company, start, remarks, ct);
            return Ok(new { requested = true, payrollStatus = status, message = "Payroll Request submitted successfully to Review/Approve" });
        }
        catch (PayrollRequestRefused ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (DBConcurrencyException ex) { return Conflict(new { message = ex.Message }); }
        catch (Exception) { return StatusCode(500, new { message = "Payroll Request submition Failed. Please Try Again" }); }
    }

    // ---- 6.2 Salary Reviewer: SalarySheetReview.aspx --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Page_Load of SalarySheetReview ("Salary Sheet Summary For Review"): the same summary as the creator's page, for the payroll row that is <b>Requested</b> with status true.
    /// Report event SalaryReviewer (25), CanRead; the answers and texts are those of <c>GET creation</c>.
    /// </summary>
    [HttpGet("review")]
    public Task<IActionResult> Review([FromQuery] string from, [FromQuery] string to, CancellationToken ct) =>
        SummaryPageAsync(WebEventValue.SalaryReviewer, "Requested", true, from, to, ct);

    public record ReviewDecision(string From, string To, string? Remarks);

    /// <summary>
    /// ApplyforApproval(Remarks, Reprocess = false): the reviewer accepts. The payroll row becomes "Reviewed" and the approvers (CanCreate on event 26) get the mail. 200
    /// { reviewed: true, payrollStatus }. Same errors as <c>POST creation/request</c>; 404 "No payroll is pending for approval within this period." when no row is Requested.
    /// </summary>
    [HttpPost("review/approve")]
    public Task<IActionResult> ApproveReview([FromBody] ReviewDecision request, CancellationToken ct) => DecideAsync(request, false, ct);

    /// <summary>
    /// ApplyforApproval(Remarks, Reprocess = true): the reviewer rejects. The row becomes "Reprocess" with status false and the creators (CanCreate on event 24) get the mail.
    /// The page asks for a reason first (its JavaScript says "Reason of reprocess."); the server itself fills in "Payroll reprocess is requested on &lt;now&gt;" when it is empty.
    /// </summary>
    [HttpPost("review/reject")]
    public Task<IActionResult> RejectReview([FromBody] ReviewDecision request, CancellationToken ct) => DecideAsync(request, true, ct);

    private async Task<IActionResult> DecideAsync(ReviewDecision request, bool reprocess, CancellationToken ct)
    {
        if (await GateAsync(WebEventValue.SalaryReviewer, ct) is { } denied) return denied;
        var remarks = request.Remarks ?? "";
        if (remarks.Length > 1000) return BadRequest(new { message = "The comment is too long (1000 characters at most)." });
        if (LegacyPassword.CheckScript(remarks) != remarks) return BadRequest(new { message = "Great, you entered script." });

        var period = await LimitedPeriodAsync(request.From, request.To, ct);
        if (period is null) return NotFound(new { message = "No salary has been processed yet." });
        var (company, start, _) = period.Value;
        try
        {
            var status = await _workflow.ReviewAsync(Domain, company, UserName, start, remarks, reprocess, ct);
            return Ok(new { reviewed = true, payrollStatus = status, message = "Payroll Request submitted successfully to Review/Approve" });
        }
        catch (PayrollRequestRefused ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (DBConcurrencyException ex) { return Conflict(new { message = ex.Message }); }
        catch (Exception) { return StatusCode(500, new { message = "Payroll Request submition Failed. Please Try Again" }); }
    }

    // ---- 6.3 Salary Approver: SalarySheetApproverView.aspx --------------------------------------------------------------------------------------------

    /// <summary>
    /// Page_Load of SalarySheetApproverView (the page still says "Salary Sheet Summary For Review"): the payroll row that is <b>Reviewed</b> with status true, else the one that is
    /// <b>Create</b> with status true (the legacy fallback); the same summary and texts as the other two pages. Report event SalaryApprover (26), CanRead.
    /// </summary>
    [HttpGet("approval")]
    public Task<IActionResult> Approval([FromQuery] string from, [FromQuery] string to, CancellationToken ct) =>
        SummaryPageAsync(WebEventValue.SalaryApprover, "Reviewed", true, from, to, ct, "Create");

    /// <summary>
    /// WebMethod Approval(Remarks, Reprocess = false): the approver approves a Reviewed payroll (row becomes Approved; creators and reviewers are mailed). 200 { approved: true,
    /// payrollStatus: "Approved" } (the legacy answered "1"). 404 "No payroll is pending to send for approval."; 500 "Something Went wrong." when the mail to the creators fails.
    /// </summary>
    [HttpPost("approval/approve")]
    public Task<IActionResult> ApproveApproval([FromBody] ReviewDecision request, CancellationToken ct) => ApprovalDecisionAsync(request, false, ct);

    /// <summary>
    /// WebMethod Approval(Remarks, Reprocess = true): the approver rejects (row becomes Reprocess with status false; creators and reviewers are mailed). 200 { approved: false,
    /// payrollStatus: "Reprocess" } (the legacy answered "2"). The page asks for a reason first (its JavaScript); the server fills in a default when it is empty.
    /// </summary>
    [HttpPost("approval/reject")]
    public Task<IActionResult> RejectApproval([FromBody] ReviewDecision request, CancellationToken ct) => ApprovalDecisionAsync(request, true, ct);

    private async Task<IActionResult> ApprovalDecisionAsync(ReviewDecision request, bool reprocess, CancellationToken ct)
    {
        if (await GateAsync(WebEventValue.SalaryApprover, ct) is { } denied) return denied;
        var remarks = request.Remarks ?? "";
        if (remarks.Length > 1000) return BadRequest(new { message = "The comment is too long (1000 characters at most)." });
        if (LegacyPassword.CheckScript(remarks) != remarks) return BadRequest(new { message = "Great, you entered script." });

        var period = await LimitedPeriodAsync(request.From, request.To, ct);
        if (period is null) return NotFound(new { message = "No salary has been processed yet." });
        var (company, start, _) = period.Value;
        try
        {
            var status = await _workflow.ApprovalAsync(Domain, company, UserName, start, remarks, reprocess, ct);
            return Ok(new { approved = !reprocess, payrollStatus = status, message = reprocess ? "Payroll Rejected" : "Payroll Approved" });
        }
        catch (PayrollRequestRefused ex) { return StatusCode(ex.Status, new { message = ex.Message }); }
        catch (DBConcurrencyException ex) { return Conflict(new { message = ex.Message }); }
        catch (Exception) { return StatusCode(500, new { message = "Something Went wrong." }); }
    }
}
