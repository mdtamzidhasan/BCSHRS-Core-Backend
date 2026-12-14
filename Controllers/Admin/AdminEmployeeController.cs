using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 4a: the read endpoints of the legacy EmployeeBasicInfoController (Member/EmployeeUI.aspx, menu EmployeeBasicInfo): the employees of the admin's
/// company and the drop-down lists of the page. Company code and database come from the admin's token (the legacy took them from the session).
/// The legacy API had no menu check of its own (the page checked the menu when it opened); here every call needs the page flag (Read).
/// </summary>
[ApiController]
[Route("api/admin/employee-basic-info")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminEmployeeController : ControllerBase, IActionFilter
{
    private readonly EmployeeBasicInfoService _emp;
    private readonly PermissionService _permissions;
    private readonly EmployeeSetupService _setup;
    private readonly EmployeeSaveService _save;
    public AdminEmployeeController(EmployeeBasicInfoService emp, PermissionService permissions, EmployeeSetupService setup, EmployeeSaveService save) { _emp = emp; _permissions = permissions; _setup = setup; _save = save; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Company => User.FindFirstValue("companyCode") ?? "";
    private string Domain => User.FindFirstValue("domain") ?? "";

    /// <summary>GetAllEmployee.</summary>
    [HttpGet("employees"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read), LogDataAccess]     // L7: the full employee list with personal data
    public async Task<IActionResult> Employees(CancellationToken ct) => Ok(await _emp.AllEmployeesAsync(Domain, Company, ct));

    /// <summary>GetJobSpaces(spaceType).</summary>
    [HttpGet("job-spaces"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> JobSpaces([FromQuery] string? spaceType, CancellationToken ct) => Ok(await _emp.JobSpacesAsync(Domain, Company, spaceType, ct) ?? []);

    /// <summary>GetDesignations(spaceType, jobSpace).</summary>
    [HttpGet("designations"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> Designations([FromQuery] string? spaceType, [FromQuery] string? jobSpace, CancellationToken ct) => Ok(await _emp.DesignationsAsync(Domain, Company, spaceType, jobSpace, ct) ?? []);

    /// <summary>GetLocation(designation): the location text, "..." when none.</summary>
    [HttpGet("location"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> Location([FromQuery] string? designation, CancellationToken ct) => Ok(new { location = await _emp.LocationAsync(Domain, Company, designation, ct) });

    /// <summary>GetCostCenter(designation): "code - name".</summary>
    [HttpGet("cost-center"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> CostCenter([FromQuery] string? designation, CancellationToken ct) => Ok(new { costCenter = await _emp.CostCenterAsync(Domain, Company, designation, ct) });

    [HttpGet("emp-categories"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> EmpCategories(CancellationToken ct) => Ok(await _emp.EmpCategoriesAsync(Domain, ct) ?? []);

    [HttpGet("grade-categories"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> GradeCategories(CancellationToken ct) => Ok(await _emp.GradeCategoriesAsync(Domain, ct) ?? []);

    [HttpGet("office-hours"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> OfficeHours(CancellationToken ct) => Ok(await _emp.OfficeHoursAsync(Domain, ct) ?? []);

    [HttpGet("salary-circles"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> SalaryCircles(CancellationToken ct) => Ok(await _emp.SalaryCirclesAsync(Domain, ct) ?? []);

    [HttpGet("tax-zones"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> TaxZones(CancellationToken ct) => Ok(await _emp.TaxZonesAsync(Domain, ct) ?? []);

    /// <summary>
    /// SaveEmployeeBasicInfo (step 4b-2): the whole legacy EmployeeBasicInfo object (property names as the legacy, e.g. employeeCode, employeeName ...; every text property must be
    /// sent, as the legacy page did). 200 { saved: true }; 400 { message: "Error: ..." } when the transaction failed (the legacy answered the text "True" / "Error: ...").
    /// Needs Create or Update of the EmployeeBasicInfo menu (the legacy page showed the Save button by these flags).
    /// </summary>
    [HttpPost("employees"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Save), ActivityLogFields("EmployeeCompanyCode", "EmployeeCode", "EmployeeName")]
    public async Task<IActionResult> SaveEmployee(EmployeeBasicInfoModel employee, CancellationToken ct)
    {
        var result = await _save.SaveAsync(Domain, Company, User.FindFirstValue("name") ?? "", employee, ct);
        return result == bool.TrueString ? Ok(new { saved = true }) : BadRequest(new { message = result });
    }

    // ---- step 4b-1: salary circles, tax zones, banks, branches ------------------------------------------------------------------------------------
    // The legacy did these changes with HTTP GET (SaveSalaryCircle, DeleteTaxZone, DeleteBank ...); here POST / DELETE. The legacy API had no menu check
    // (the page showed the buttons by the flags of GetAccessInfoEmployeeBasicInfo): save needs Create or Update, delete needs Delete of menu EmployeeBasicInfo.

    public record CircleRequest(string? SalaryCircle, string? SalaryCircleOld);
    public record TaxZoneRequest(string? TaxZone, string? TaxZoneOld);
    public record BankRequest(string? BankName, string? Description, string? BankNameOld);
    public record BranchRequest(string? BankName, string? BranchName, string? Description, string? BranchNameOld);

    /// <summary>SaveSalaryCircle: the refreshed list (empty when no row was affected).</summary>
    [HttpPost("salary-circles"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Save)]
    public async Task<IActionResult> SaveSalaryCircle(CircleRequest r, CancellationToken ct) => Ok(await _setup.SaveSalaryCircleAsync(Domain, r.SalaryCircle, r.SalaryCircleOld, ct) ?? []);

    [HttpDelete("salary-circles"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Delete)]
    public async Task<IActionResult> DeleteSalaryCircle([FromQuery] string? salaryCircle, CancellationToken ct) => Ok(await _setup.DeleteSalaryCircleAsync(Domain, salaryCircle, ct) ?? []);

    [HttpPost("tax-zones"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Save)]
    public async Task<IActionResult> SaveTaxZone(TaxZoneRequest r, CancellationToken ct) => Ok(await _setup.SaveTaxZoneAsync(Domain, r.TaxZone, r.TaxZoneOld, ct) ?? []);

    [HttpDelete("tax-zones"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Delete)]
    public async Task<IActionResult> DeleteTaxZone([FromQuery] string? taxZone, CancellationToken ct) => Ok(await _setup.DeleteTaxZoneAsync(Domain, taxZone, ct) ?? []);

    /// <summary>GetCompanyBanks: the banks of the company (names).</summary>
    [HttpGet("company-banks"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> CompanyBanks(CancellationToken ct) => Ok(await _setup.CompanyBanksAsync(Domain, Company, ct) ?? []);

    /// <summary>GetBankCollection: every bank with its description.</summary>
    [HttpGet("banks"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> Banks(CancellationToken ct) => Ok(await _setup.BanksAsync(Domain, ct) ?? []);

    /// <summary>SaveBank: { saved } (the legacy answered the text "True" / "False").</summary>
    [HttpPost("banks"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Save)]
    public async Task<IActionResult> SaveBank(BankRequest r, CancellationToken ct) => Ok(new { saved = await _setup.SaveBankAsync(Domain, r.BankName, r.Description, r.BankNameOld, ct) });

    [HttpDelete("banks"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Delete)]
    public async Task<IActionResult> DeleteBank([FromQuery] string? bankName, CancellationToken ct) => Ok(new { deleted = await _setup.DeleteBankAsync(Domain, bankName, ct) });

    /// <summary>GetBranchCollection(bank): the branches of a bank with their description.</summary>
    [HttpGet("bank-branches"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> Branches([FromQuery] string? bank, CancellationToken ct) => Ok(await _setup.BranchesAsync(Domain, bank, ct) ?? []);

    /// <summary>GetEmployeeBankBranch(bank): the branch names.</summary>
    [HttpGet("employee-bank-branches"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> EmployeeBranchNames([FromQuery] string? bank, CancellationToken ct) => Ok(await _setup.EmployeeBranchNamesAsync(Domain, bank, ct) ?? []);

    [HttpGet("company-bank-branches"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> CompanyBranches([FromQuery] string? bank, CancellationToken ct) => Ok(await _setup.CompanyBranchesAsync(Domain, Company, bank, ct) ?? []);

    [HttpGet("company-bank-accounts"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Read)]
    public async Task<IActionResult> CompanyAccounts([FromQuery] string? bank, [FromQuery] string? bankBranch, CancellationToken ct) => Ok(await _setup.CompanyAccountsAsync(Domain, Company, bank, bankBranch, ct) ?? []);

    [HttpPost("bank-branches"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Save)]
    public async Task<IActionResult> SaveBranch(BranchRequest r, CancellationToken ct) => Ok(new { saved = await _setup.SaveBranchAsync(Domain, r.BankName, r.BranchName, r.Description, r.BranchNameOld, ct) });

    [HttpDelete("bank-branches"), HasPermission(WebEventValue.EmployeeBasicInfo, Operation.Delete)]
    public async Task<IActionResult> DeleteBranch([FromQuery] string? bankName, [FromQuery] string? branchName, CancellationToken ct) => Ok(new { deleted = await _setup.DeleteBranchAsync(Domain, bankName, branchName, ct) });

    /// <summary>GetAccessInfoEmployeeBasicInfo: the role's flags of this menu (the page used them to show / hide its buttons).</summary>
    [HttpGet("access-info")]
    public async Task<IActionResult> AccessInfo(CancellationToken ct)
    {
        var name = User.FindFirstValue("name");
        if (name is null || !int.TryParse(User.FindFirstValue("companyProfileId"), out var company)) return Unauthorized();
        var roleId = await _permissions.GetRoleIdAsync(name, company, ct);
        var menu = roleId is null ? null : (await _permissions.GetMenusAsync(roleId.Value, ct)).FirstOrDefault(m => m.MenuId == WebEventValue.EmployeeBasicInfo);
        return Ok(new { menuSelect = menu?.Active ?? false, createSelect = menu?.CanCreate ?? false, updateSelect = menu?.CanUpdate ?? false, deleteSelect = menu?.CanDelete ?? false });
    }
}
