using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.SalaryComp;

/// <summary>
/// Step 8.4: SalaryComp/DeductionSorting.aspx (menu Deduction Comp. Sorting and Grouping, 39) and SalaryComp/DeductionComponentMapping.aspx (no menu and no menu check in the legacy; here the flags of menu
/// 39). The page pair of 8.2 for the deduction components: the same endpoints and rules; the components are the 26 fixed deductions of the company (D01 ... D26, no income year).
/// </summary>
[ApiController]
[Route("api/admin/deduction-components")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminDeductionComponentSetupController : ControllerBase, IActionFilter
{
    private readonly SalaryComponentSetupService _setup;
    private readonly ComponentGroupService _groups;
    public AdminDeductionComponentSetupController(SalaryComponentSetupService setup, ComponentGroupService groups) { _setup = setup; _groups = groups; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private string Company => User.FindFirstValue("companyCode") ?? "";

    public record SortingBody(List<SortingRow>? Components);
    public record MappingBody(string? GroupId, List<string>? ComponentCodes);

    /// <summary>GetSortedDeductionComponentsList + GetDedcutionItemGroup: { groups, components: [{ componentCode, componentName, sortName, subCode, sl, groupId }] }.</summary>
    [HttpGet("sorting"), HasPermission(WebEventValue.DeductionCompGrouping, Operation.Read)]
    public async Task<IActionResult> Sorting(CancellationToken ct) => Ok(new
    {
        groups = await _groups.ListAsync(ComponentGroupKind.Deduction, Domain, Company, ct),
        components = await _setup.SortingListAsync(ComponentGroupKind.Deduction, Domain, Company, null, ct),
    });

    /// <summary>SaveDeductionOrder: the whole list. 200 { saved: true } or 400 { message }.</summary>
    [HttpPost("sorting"), HasPermission(WebEventValue.DeductionCompGrouping, Operation.Save)]
    public async Task<IActionResult> SaveSorting([FromBody] SortingBody body, CancellationToken ct)
    {
        var rows = body.Components ?? [];
        if (rows.Any(r => ComponentGroupInput.HasSpecialCharacters(r.SubCode))) return BadRequest(new { message = "Special characters are not allowed." });
        var result = await _setup.SaveSortingAsync(ComponentGroupKind.Deduction, Domain, Company, rows, ct);
        return result == "1" ? Ok(new { saved = true }) : BadRequest(new { message = result });
    }

    /// <summary>GetDeductionComponentsList / GetDeductionCompCollectionWithGroupId: { groups, components: [{ componentCode, componentName, selected }] }.</summary>
    [HttpGet("mapping"), HasPermission(WebEventValue.DeductionCompGrouping, Operation.Read)]
    public async Task<IActionResult> Mapping([FromQuery] string? groupId, CancellationToken ct) => Ok(new
    {
        groups = await _groups.ListAsync(ComponentGroupKind.Deduction, Domain, Company, ct),
        components = await _setup.MappingListAsync(ComponentGroupKind.Deduction, Domain, Company, null, groupId ?? "", ct),
    });

    /// <summary>CreateDeductionCompGrouping: the ticked components become the group's components. 200 { saved }; 400 "Select a group."; 409 when a component is in another group.</summary>
    [HttpPost("mapping"), HasPermission(WebEventValue.DeductionCompGrouping, Operation.Save)]
    public async Task<IActionResult> SaveMapping([FromBody] MappingBody body, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(body.GroupId)) return BadRequest(new { message = "Select a group." });
        var problem = await _setup.SaveMappingAsync(ComponentGroupKind.Deduction, Domain, Company, body.GroupId, body.ComponentCodes ?? [], ct);
        return problem is null ? Ok(new { saved = true }) : Conflict(new { message = problem });
    }
}
