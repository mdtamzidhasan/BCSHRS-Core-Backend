using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.SalaryComp;

/// <summary>
/// Step 8.3: SalaryComp/DeductionCompGroup.aspx (menu Deduction Comp Group, 38): the same page as the salary group page (8.1) for the deduction components (GetDedcutionItemGroup, CreateDeductionGroup,
/// DeleteDeductionGroup). Same menu rules: Read to list, Create (id 0) / Update (id > 0) to save, Delete to delete; desktop users only.
/// </summary>
[ApiController]
[Route("api/admin/deduction-component-groups")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminDeductionComponentGroupController : ControllerBase, IActionFilter
{
    private readonly ComponentGroupService _groups;
    private readonly IAuthorizationService _authorization;
    public AdminDeductionComponentGroupController(ComponentGroupService groups, IAuthorizationService authorization) { _groups = groups; _authorization = authorization; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private string Company => User.FindFirstValue("companyCode") ?? "";

    public record SaveBody(int Id, string? GroupId, string? GroupName);
    public record DeleteBody(string? GroupId);

    /// <summary>GetDedcutionItemGroup: [{ id, groupId, groupName }] of the company.</summary>
    [HttpGet, HasPermission(WebEventValue.DeductionGroup, Operation.Read)]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _groups.ListAsync(ComponentGroupKind.Deduction, Domain, Company, ct));

    /// <summary>CreateDeductionGroup: as the salary page: 200 { id }, 400 { message } (the page's checks), 404 (not a group of this company), 409 (the group id exists).</summary>
    [HttpPost, HasPermission(WebEventValue.DeductionGroup, Operation.Save)]
    public async Task<IActionResult> Save([FromBody] SaveBody body, CancellationToken ct)
    {
        var operation = body.Id > 0 ? Operation.Update : Operation.Create;
        if (!(await _authorization.AuthorizeAsync(User, null, $"{HasPermissionAttribute.Prefix}{WebEventValue.DeductionGroup}:{operation}")).Succeeded) return Forbid();

        var problem = ComponentGroupInput.Check(body.GroupId, body.GroupName);
        if (problem is not null) return BadRequest(new { message = problem });
        if (body.Id > 0 && !await _groups.OwnsAsync(ComponentGroupKind.Deduction, Domain, Company, body.Id, ct)) return NotFound(new { message = "Group not found." });
        try
        {
            return Ok(new { id = await _groups.SaveAsync(ComponentGroupKind.Deduction, Domain, Company, body.Id, body.GroupId!, body.GroupName!, ct) });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 2627)
        {
            return Conflict(new { message = "A group with this Group Id already exists." });
        }
    }

    /// <summary>DeleteDeductionGroup: deletes the group's mapping rows and the group. 200 { deleted: true } whatever happened, like the legacy "1".</summary>
    [HttpPost("delete"), HasPermission(WebEventValue.DeductionGroup, Operation.Delete)]
    public async Task<IActionResult> Delete([FromBody] DeleteBody body, CancellationToken ct)
    {
        await _groups.DeleteGroupAsync(ComponentGroupKind.Deduction, Domain, Company, body.GroupId ?? "", ct);          // errors dropped as in the legacy
        return Ok(new { deleted = true });
    }
}
