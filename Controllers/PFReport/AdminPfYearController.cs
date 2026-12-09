using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.PFReport;

/// <summary>
/// Step 9.1: PFReport/PFYearUI.aspx. The menus "Create PF Year" (49) and "PF Year" (51) open the same page; the legacy page checked only the session. Here a role needs the flag of EITHER menu: Read to see the
/// current year, Create or Update to create a year or the next year. Desktop users only.
/// </summary>
[ApiController]
[Route("api/admin/pf-year")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminPfYearController : ControllerBase, IActionFilter
{
    private readonly PfYearService _years;
    private readonly IAuthorizationService _authorization;
    public AdminPfYearController(PfYearService years, IAuthorizationService authorization) { _years = years; _authorization = authorization; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private string Company => User.FindFirstValue("companyCode") ?? "";

    private async Task<bool> AllowedAsync(Operation operation)
    {
        foreach (var menu in new[] { WebEventValue.CreatePfYear, WebEventValue.PfYearMenu })
            if ((await _authorization.AuthorizeAsync(User, null, $"{HasPermissionAttribute.Prefix}{menu}:{operation}")).Succeeded) return true;
        return false;
    }

    public record CreateBody(int StartMonth, int StartYear, int EndMonth, int EndYear);

    /// <summary>Page_Load: { currentYear: { pfYear, startMonth, endMonth } | null } - with a current year the page offers "Create Next Year", without one "Create PF Year".</summary>
    [HttpGet]
    public async Task<IActionResult> Current(CancellationToken ct)
    {
        if (!await AllowedAsync(Operation.Read)) return Forbid();
        return Ok(new { currentYear = await _years.CurrentYearAsync(Domain, Company, ct) });
    }

    /// <summary>"Create PF Year": 200 { message: "New PF Year is created.", pfYear }, or 400 { message: "Select a PF Year ." } when a month or year is missing / not valid.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateBody body, CancellationToken ct)
    {
        if (!await AllowedAsync(Operation.Save)) return Forbid();
        if (body.StartMonth is < 1 or > 12 || body.EndMonth is < 1 or > 12 || body.StartYear is < 1900 or > 2200 || body.EndYear is < 1900 or > 2200) return BadRequest(new { message = "Select a PF Year ." });
        var year = await _years.CreateYearAsync(Domain, Company, body.StartMonth, body.StartYear, body.EndMonth, body.EndYear, ct);
        return Ok(new { message = "New PF Year is created.", pfYear = year });
    }

    /// <summary>"Create Next Year": 200 { message: "Next Year is created" } or 400 { message } (the legacy alert text of the failure; nothing is saved then).</summary>
    [HttpPost("next")]
    public async Task<IActionResult> Next([FromQuery] string? currentYear, CancellationToken ct)
    {
        if (!await AllowedAsync(Operation.Save)) return Forbid();
        var (ok, message) = await _years.CreateNextYearAsync(Domain, Company, ct, string.IsNullOrWhiteSpace(currentYear) ? null : currentYear.Trim());
        return ok ? Ok(new { message }) : BadRequest(new { message });
    }
}
