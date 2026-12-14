using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 6.3: Member/PayrollHistory.aspx and Member/PayrollDetailHistory.aspx (menu Payroll History, 48): the payroll rows of the admin's company and one row in detail. The legacy pages
/// checked the menu (MenuSelect) on open; here Read of menu 48 is needed for both calls.
/// </summary>
[ApiController]
[Route("api/admin/payroll-history")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminPayrollHistoryController : ControllerBase, IActionFilter
{
    private readonly SalaryWorkflowService _workflow;
    private readonly ReportFoundationService _foundation;
    public AdminPayrollHistoryController(SalaryWorkflowService workflow, ReportFoundationService foundation) { _workflow = workflow; _foundation = foundation; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";

    private async Task<string> CompanyCodeAsync(CancellationToken ct)
    {
        int.TryParse(User.FindFirstValue("companyProfileId"), out var profile);
        var company = await _foundation.GetCompanyAsync(Domain, User.FindFirstValue("companyCode") ?? "", profile, ct) ?? throw new InvalidOperationException("Company not found.");
        return company.CompanyCode;
    }

    /// <summary>The page sizes the list offers (the "Show N entries" list of the legacy DataTables grids).</summary>
    public static readonly int[] PageSizes = [10, 25, 50, 100];

    /// <summary>
    /// The grid of PayrollHistory.aspx (SelectAllPayrollHistory: oldest month first; the page numbered the rows itself, "SL No." = position + 1). The legacy grid showed every row; the answer is now one page:
    /// { items, total, page, pageSize } (page from 1, pageSize 10 / 25 / 50 / 100, default 25). A page after the last one answers the last page. The SP is unchanged (it returns every row of the company; the largest
    /// local company has about 1900), only the page is sent, so the answer stays small.
    /// </summary>
    [HttpGet, HasPermission(WebEventValue.PayrollHistory, Operation.Read)]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        if (!PageSizes.Contains(pageSize)) return BadRequest(new { message = "The page size must be 10, 25, 50 or 100." });
        var all = await _workflow.ListHistoryAsync(Domain, await CompanyCodeAsync(ct), ct);
        var pages = Math.Max(1, (int)Math.Ceiling(all.Count / (double)pageSize));
        var current = Math.Clamp(page, 1, pages);
        return Ok(new { items = all.Skip((current - 1) * pageSize).Take(pageSize), total = all.Count, page = current, pageSize });
    }

    /// <summary>
    /// PayrollDetailHistory.aspx?id=: every column of one row. The legacy page looked the id up with no company filter (any admin could read the payroll rows — remarks, reviewer,
    /// approver — of every other company of the database by changing the id); the API answers 404 for a row of another company.
    /// </summary>
    [HttpGet("{id:int}"), HasPermission(WebEventValue.PayrollHistory, Operation.Read)]
    public async Task<IActionResult> One(int id, CancellationToken ct)
    {
        var row = await _workflow.GetHistoryByIdAsync(Domain, id, ct);
        if (row is null || !string.Equals(row.CompanyCode, await CompanyCodeAsync(ct), StringComparison.OrdinalIgnoreCase)) return NotFound(new { message = "Payroll history not found." });
        return Ok(row);
    }
}
