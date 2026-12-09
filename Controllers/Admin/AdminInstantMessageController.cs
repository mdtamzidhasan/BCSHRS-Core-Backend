using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 8.5: Member/InstantMessage.aspx (menu Instant Message, 41). The legacy page and its Web methods checked only the session; here the flags of menu 41: Read for the lists, Create or Update to send.
/// Desktop users only.
/// </summary>
[ApiController]
[Route("api/admin/instant-message")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminInstantMessageController : ControllerBase, IActionFilter
{
    /// <summary>A text of this length or longer is refused (new: the legacy had no limit; the text goes into a gateway request).</summary>
    public const int MaxMessageLength = 1000;

    private readonly InstantMessageService _messages;
    private readonly ReportFoundationService _foundation;
    public AdminInstantMessageController(InstantMessageService messages, ReportFoundationService foundation) { _messages = messages; _foundation = foundation; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private string Company => User.FindFirstValue("companyCode") ?? "";

    public record SendBody(List<string>? EmployeeCodes, string? Message);

    /// <summary>Page_Load: the Dept drop-down (the name is the value) and the Costcenter drop-down.</summary>
    [HttpGet("filters"), HasPermission(WebEventValue.InstantMessage, Operation.Read)]
    public async Task<IActionResult> Filters(CancellationToken ct) => Ok(new
    {
        departments = (await _foundation.DepartmentsAsync(Domain, Company, ct)).Select(x => x.Name),
        costCenters = (await _foundation.CostCentersAsync(Domain, Company, ct)).Select(x => new { costcenterName = x.Name, costcenterCode = x.Code }),
    });

    /// <summary>"Add Employee": type 2 = all, 3 = department (value = the name), 4 = cost centre (value = the code). 400 "Select report type." for another type; 404 when nobody is found.</summary>
    [HttpGet("employees"), HasPermission(WebEventValue.InstantMessage, Operation.Read)]
    public async Task<IActionResult> Employees([FromQuery] int type, [FromQuery] string? value, CancellationToken ct)
    {
        if (type is < 2 or > 4) return BadRequest(new { message = "Select report type." });
        if (type >= 3 && string.IsNullOrEmpty(value)) return BadRequest(new { message = "Select a value for the scope." });
        var list = await _messages.EmployeesAsync(Domain, Company, type, value, ct);
        return list is null ? NotFound(new { message = "Sorry, data is not available." })
            : Ok(list.Select(e => new { code = e.Code, ename = e.Name, desig = e.Designation, dept = e.Department, mobile = e.Mobile }));
    }

    /// <summary>
    /// "Sent" -> CreateMessage. The body names the chosen employees by CODE (the legacy posted their names and mobile numbers from the browser, so anybody could send a text to any number through the company's
    /// gateway; the server now takes the name and number from the database, for employees of the caller's company only). 200 { message, sent, skipped } or 400 { message }: "Select employee.", the page's
    /// script check, or the failure text of the gateway.
    /// </summary>
    [HttpPost("send"), HasPermission(WebEventValue.InstantMessage, Operation.Save)]
    public async Task<IActionResult> Send([FromBody] SendBody body, CancellationToken ct)
    {
        var codes = body.EmployeeCodes ?? [];
        if (codes.Count < 1) return BadRequest(new { message = "Select employee." });
        var text = body.Message ?? "";
        if (ComponentGroupInput.HasScript(text)) return BadRequest(new { message = "Great! you entered script." });
        if (text.Length >= MaxMessageLength) return BadRequest(new { message = $"The message must be shorter than {MaxMessageLength} characters." });

        var employees = await _messages.LookupAsync(Domain, Company, codes, ct);
        var result = await _messages.SendAsync(employees, text, ct);
        return result.Ok ? Ok(new { message = result.Message, sent = result.Sent, skipped = result.Skipped }) : BadRequest(new { message = result.Message, sent = result.Sent, skipped = result.Skipped });
    }
}
