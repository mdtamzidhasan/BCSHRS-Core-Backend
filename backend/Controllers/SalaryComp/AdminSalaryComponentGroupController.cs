using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.SalaryComp;

/// <summary>
/// Step 8.1: SalaryComp/SalCompGroup.aspx (menu Sal Comp Group, 36): the groups a salary component can be put into. The legacy page and its three Web API methods (GetSalaryItemGroup, CreateGroup,
/// DeleteGroup) checked the menu in the page only (MenuSelect) and nothing in the API; the API needs the menu flags of the page: Read to list, Create / Update to save, Delete to delete.
/// </summary>
[ApiController]
[Route("api/admin/salary-component-groups")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminSalaryComponentGroupController : ControllerBase, IActionFilter
{
    private readonly ComponentGroupService _groups;
    private readonly IAuthorizationService _authorization;
    public AdminSalaryComponentGroupController(ComponentGroupService groups, IAuthorizationService authorization) { _groups = groups; _authorization = authorization; }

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

    /// <summary>GetSalaryItemGroup: [{ id, groupId, groupName }] of the company (empty when it has none).</summary>
    [HttpGet, HasPermission(WebEventValue.SalaryComponentGroup, Operation.Read)]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await _groups.ListAsync(ComponentGroupKind.Salary, Domain, Company, ct));

    /// <summary>
    /// CreateGroup: id 0 (the page's empty hidden field) creates, an id updates that row. 200 { id }, or 400 { message } with the legacy alert text of the page's own checks (now also checked here),
    /// 404 when the id is not a group of this company.
    /// </summary>
    [HttpPost, HasPermission(WebEventValue.SalaryComponentGroup, Operation.Save)]
    public async Task<IActionResult> Save([FromBody] SaveBody body, CancellationToken ct)
    {
        var operation = body.Id > 0 ? Operation.Update : Operation.Create;
        if (!(await _authorization.AuthorizeAsync(User, null, $"{HasPermissionAttribute.Prefix}{WebEventValue.SalaryComponentGroup}:{operation}")).Succeeded) return Forbid();

        var problem = ComponentGroupInput.Check(body.GroupId, body.GroupName);
        if (problem is not null) return BadRequest(new { message = problem });
        if (body.Id > 0 && !await _groups.OwnsAsync(ComponentGroupKind.Salary, Domain, Company, body.Id, ct)) return NotFound(new { message = "Group not found." });

        try
        {
            var id = await _groups.SaveAsync(ComponentGroupKind.Salary, Domain, Company, body.Id, body.GroupId!, body.GroupName!, ct);
            return Ok(new { id });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 2627)
        {
            // the key of the table is (company, group id); the legacy page got an HTTP 500 and showed nothing
            return Conflict(new { message = "A group with this Group Id already exists." });
        }
    }

    /// <summary>DeleteGroup: deletes the SALARY group and its mapping rows (legacy bug #30 fixed: the legacy deleted the deduction group). 200 { deleted: true } whatever happened, like the legacy "1".</summary>
    [HttpPost("delete"), HasPermission(WebEventValue.SalaryComponentGroup, Operation.Delete)]
    public async Task<IActionResult> Delete([FromBody] DeleteBody body, CancellationToken ct)
    {
        await _groups.DeleteGroupAsync(ComponentGroupKind.Salary, Domain, Company, body.GroupId ?? "", ct);
        return Ok(new { deleted = true });
    }
}
