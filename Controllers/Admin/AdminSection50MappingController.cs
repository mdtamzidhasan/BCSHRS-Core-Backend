using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 5.5b: Member/Section150Mapping.aspx (menu Section 50 Mapping, 40). The legacy page and its two Web API methods had no menu check, only the session; the API
/// needs the menu flags of the page: Read to list, Create or Update to save.
/// </summary>
[ApiController]
[Route("api/admin/section50-mapping")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminSection50MappingController : ControllerBase, IActionFilter
{
    /// <summary>The Section 50 numbers the legacy drop-down offered (the page's ng-options 5 … 16).</summary>
    private static readonly int[] Options = [5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

    private readonly Section50MappingService _mapping;
    public AdminSection50MappingController(Section50MappingService mapping) => _mapping = mapping;

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";

    public record SaveItem(string? ComponentCode, int Section150);

    /// <summary>GetSalaryComponentsList: every salary component of the database with its Section 50 number (0 = not mapped), plus the numbers the page offers.</summary>
    [HttpGet, HasPermission(WebEventValue.Section50Mapping, Operation.Read)]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(new { options = Options, components = await _mapping.ListAsync(Domain, ct) });

    /// <summary>
    /// Save: the whole posted list (the legacy page posted every component, changed or not). 200 { saved: true }, or 400 { message } with the exception text when a component
    /// failed (the ones before it stay saved). The legacy answered the text "1" / the message.
    /// </summary>
    [HttpPost, HasPermission(WebEventValue.Section50Mapping, Operation.Save)]
    public async Task<IActionResult> Save([FromBody] List<SaveItem> components, CancellationToken ct)
    {
        var result = await _mapping.SaveAsync(Domain, (components ?? []).Select(c => new SalaryComponentRow(c.ComponentCode ?? "", "", c.Section150)), ct);
        return result == "1" ? Ok(new { saved = true }) : BadRequest(new { message = result });
    }
}
