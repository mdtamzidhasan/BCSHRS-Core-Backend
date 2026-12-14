using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 4c-1: the read endpoints of the legacy EmployeeController (Member/JobInfoUI.aspx, menu EmployeeJobInfo): the current job info of the employees, the drop-down
/// lists, and the earnings / deductions of an employee. Company code (as stored in TT_COMPANIES) and database come from the admin's token / the company row.
/// The legacy API had no menu check of its own (the page checked the menu when it opened); here every call needs the page flag (Read).
/// </summary>
[ApiController]
[Route("api/admin/employee-job-info")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminEmployeeJobController : ControllerBase, IActionFilter
{
    private readonly EmployeeJobService _job;
    private readonly EmployeeBasicInfoService _lists;
    private readonly PermissionService _permissions;
    private readonly EmployeeJobSaveService _save;
    public AdminEmployeeJobController(EmployeeJobService job, EmployeeBasicInfoService lists, PermissionService permissions, EmployeeJobSaveService save) { _job = job; _lists = lists; _permissions = permissions; _save = save; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private string Company => User.FindFirstValue("companyCode") ?? "";

    private async Task<JobCompanyInfo> CompanyAsync(CancellationToken ct) =>
        await _job.CompanyInfoAsync(Domain, Company, ct) ?? throw new InvalidOperationException("Company not found.");

    /// <summary>GetEmployees: the current job info of every employee (sorted by code).</summary>
    [HttpGet("employees"), HasPermission(WebEventValue.EmployeeJobInfo, Operation.Read), LogDataAccess]     // L7
    public async Task<IActionResult> Employees(CancellationToken ct) => Ok(await _job.EmployeesAsync(Domain, (await CompanyAsync(ct)).Code, "", ct) ?? []);

    [HttpGet("job-spaces"), HasPermission(WebEventValue.EmployeeJobInfo, Operation.Read)]
    public async Task<IActionResult> JobSpaces([FromQuery] string? spaceType, CancellationToken ct) => Ok(await _lists.JobSpacesAsync(Domain, (await CompanyAsync(ct)).Code, spaceType, ct) ?? []);

    [HttpGet("grade-categories"), HasPermission(WebEventValue.EmployeeJobInfo, Operation.Read)]
    public async Task<IActionResult> GradeCategories(CancellationToken ct) => Ok(await _lists.GradeCategoriesAsync(Domain, ct) ?? []);

    [HttpGet("designations"), HasPermission(WebEventValue.EmployeeJobInfo, Operation.Read)]
    public async Task<IActionResult> Designations([FromQuery] string? spaceType, [FromQuery] string? jobSpace, CancellationToken ct) =>
        Ok(await _lists.DesignationsAsync(Domain, (await CompanyAsync(ct)).Code, spaceType, jobSpace, ct) ?? []);

    /// <summary>GetEarnings(code): the earnings of the employee for the current income year of the company.</summary>
    [HttpGet("earnings"), HasPermission(WebEventValue.EmployeeJobInfo, Operation.Read), LogDataAccess]     // L7: one employee's amounts
    public async Task<IActionResult> Earnings([FromQuery] string? code, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        return Ok(await _job.EarningsAsync(Domain, company.Code, company.IncomeYear, code, ct) ?? []);
    }

    /// <summary>GetDeduction(code): amounts, captions and switches of the deductions of the employee.</summary>
    [HttpGet("deduction"), HasPermission(WebEventValue.EmployeeJobInfo, Operation.Read), LogDataAccess]     // L7
    public async Task<IActionResult> Deduction([FromQuery] string? code, CancellationToken ct) => Ok(await _job.DeductionAsync(Domain, await CompanyAsync(ct), code, ct));

    /// <summary>
    /// AddJobInfo (step 4c-2): the legacy JobInfo object { addTransfer, transfer, addEarning, earnings, addDeduction, deduction, grossSalary } (property names as the legacy, see
    /// GET deduction / earnings for the shape). 200 { saved: true }; 400 { message } with the exception message (the legacy answered "1" or the message).
    /// Needs Create or Update of the EmployeeJobInfo menu (the legacy page showed the Save button by these flags).
    /// </summary>
    [HttpPost("job-info"), HasPermission(WebEventValue.EmployeeJobInfo, Operation.Save), ActivityLogFields("Transfer.EmpCode", "Deduction.EmpCode", "AddTransfer", "AddEarning", "AddDeduction", "Earnings")]
    public async Task<IActionResult> AddJobInfo(JobInfoModel jobInfo, CancellationToken ct)
    {
        var result = await _save.AddJobInfoAsync(Domain, Company, User.FindFirstValue("name") ?? "", jobInfo, ct);
        return result == "1" ? Ok(new { saved = true }) : BadRequest(new { message = result });
    }

    /// <summary>GetAccessInfoJobInfo: the role's flags of this menu (the page used them to show / hide its buttons).</summary>
    [HttpGet("access-info")]
    public async Task<IActionResult> AccessInfo(CancellationToken ct)
    {
        var name = User.FindFirstValue("name");
        if (name is null || !int.TryParse(User.FindFirstValue("companyProfileId"), out var company)) return Unauthorized();
        var roleId = await _permissions.GetRoleIdAsync(name, company, ct);
        var menu = roleId is null ? null : (await _permissions.GetMenusAsync(roleId.Value, ct)).FirstOrDefault(m => m.MenuId == WebEventValue.EmployeeJobInfo);
        return Ok(new { menuSelect = menu?.Active ?? false, createSelect = menu?.CanCreate ?? false, updateSelect = menu?.CanUpdate ?? false, deleteSelect = menu?.CanDelete ?? false });
    }
}
