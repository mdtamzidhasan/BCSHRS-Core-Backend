using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.SalaryComp;

/// <summary>
/// Step 8.2: SalaryComp/SalCompSort.aspx (menu Sal. Comp. Sorting and Grouping, 37) and SalaryComp/SalaryComponentMapping.aspx (no menu and no menu check in the legacy; here it needs the flags of menu 37, the
/// "grouping" menu). The legacy Web API methods checked only the session; here: Read to list, Create or Update to save, desktop users only.
/// </summary>
[ApiController]
[Route("api/admin/salary-components")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminSalaryComponentSetupController : ControllerBase, IActionFilter
{
    private readonly SalaryComponentSetupService _setup;
    private readonly ComponentGroupService _groups;
    private readonly ReportFoundationService _foundation;
    public AdminSalaryComponentSetupController(SalaryComponentSetupService setup, ComponentGroupService groups, ReportFoundationService foundation) { _setup = setup; _groups = groups; _foundation = foundation; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private string Company => User.FindFirstValue("companyCode") ?? "";

    /// <summary>The income year of the company (the legacy session's CurrentIncomeYear): the components are the ones of that year.</summary>
    private async Task<string?> IncomeYearAsync(CancellationToken ct)
    {
        int.TryParse(User.FindFirstValue("companyProfileId"), out var profile);
        return (await _foundation.GetCompanyAsync(Domain, Company, profile, ct))?.CurrentIncomeYear;
    }

    public record SortingBody(List<SortingRow>? Components);
    public record MappingBody(string? GroupId, List<string>? ComponentCodes);

    /// <summary>GetSortedSalaryComponentsList + GetSalaryItemGroup: { groups: [{ id, groupId, groupName }], components: [{ componentCode, componentName, sortName, subCode, sl, groupId }] }.</summary>
    [HttpGet("sorting"), HasPermission(WebEventValue.SalaryCompGrouping, Operation.Read)]
    public async Task<IActionResult> Sorting(CancellationToken ct) => Ok(new
    {
        groups = await _groups.ListAsync(ComponentGroupKind.Salary, Domain, Company, ct),
        components = await _setup.SortingListAsync(ComponentGroupKind.Salary, Domain, Company, await IncomeYearAsync(ct), ct),
    });

    /// <summary>SaveSortinOrder: the whole list. 200 { saved: true } or 400 { message } (the page's own check of Sub Code, or the first error of the database; the rows before it stay saved).</summary>
    [HttpPost("sorting"), HasPermission(WebEventValue.SalaryCompGrouping, Operation.Save)]
    public async Task<IActionResult> SaveSorting([FromBody] SortingBody body, CancellationToken ct)
    {
        var rows = body.Components ?? [];
        // the legacy page refused special characters in Sub Code (and in SL, which is a number here) before it posted anything; the Web API did not look
        if (rows.Any(r => ComponentGroupInput.HasSpecialCharacters(r.SubCode))) return BadRequest(new { message = "Special characters are not allowed." });
        var result = await _setup.SaveSortingAsync(ComponentGroupKind.Salary, Domain, Company, rows, ct);
        return result == "1" ? Ok(new { saved = true }) : BadRequest(new { message = result });
    }

    /// <summary>GetCompanySalaryComponentsList / GetSalCompCollectionWithGroupId: { groups, components: [{ componentCode, componentName, selected }] } (nothing ticked without a groupId).</summary>
    [HttpGet("mapping"), HasPermission(WebEventValue.SalaryCompGrouping, Operation.Read)]
    public async Task<IActionResult> Mapping([FromQuery] string? groupId, CancellationToken ct) => Ok(new
    {
        groups = await _groups.ListAsync(ComponentGroupKind.Salary, Domain, Company, ct),
        components = await _setup.MappingListAsync(ComponentGroupKind.Salary, Domain, Company, await IncomeYearAsync(ct), groupId ?? "", ct),
    });

    /// <summary>CreateSalaryCompGrouping: the ticked components become the group's components. 200 { saved: true }; 400 "Select a group." (the page's alert), or the message of a component that is in another group.</summary>
    [HttpPost("mapping"), HasPermission(WebEventValue.SalaryCompGrouping, Operation.Save)]
    public async Task<IActionResult> SaveMapping([FromBody] MappingBody body, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(body.GroupId)) return BadRequest(new { message = "Select a group." });
        var problem = await _setup.SaveMappingAsync(ComponentGroupKind.Salary, Domain, Company, body.GroupId, body.ComponentCodes ?? [], ct);
        return problem is null ? Ok(new { saved = true }) : Conflict(new { message = problem });
    }
}
