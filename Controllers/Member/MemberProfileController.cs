using BCSHRS.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Member;

/// <summary>Step 11: Member/AddMobileNo.aspx and Member/ChangeUserName.aspx. Members only (the legacy pages needed a verified member session, and no menu or event check).</summary>
[ApiController]
[Route("api/member/profile")]
[Authorize]
public class MemberProfileController : ControllerBase, IActionFilter
{
    private readonly MemberProfileService _profile;
    public MemberProfileController(MemberProfileService profile) => _profile = profile;

    [NonAction]
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Member) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    /// <summary>Page_Load of AddMobileNo.aspx: { currentMobile } (null unless it matches the mobile rule).</summary>
    [HttpGet("mobile")]
    public async Task<IActionResult> Mobile(CancellationToken ct) =>
        Ok(new { currentMobile = await _profile.CurrentMobileAsync(User.FindFirstValue("companyCode") ?? "", User.FindFirstValue("employeeId") ?? "", ct) });

    public record MobileBody(string? Mobile);

    /// <summary>btnAddMobileNumber_Click: 200 { message } or the status and { message } of <see cref="MemberProfileService.AddMobileAsync"/>.</summary>
    [HttpPut("mobile")]
    public async Task<IActionResult> AddMobile([FromBody] MobileBody body, CancellationToken ct)
    {
        var r = await _profile.AddMobileAsync(User.FindFirstValue("companyCode") ?? "", User.FindFirstValue("employeeId") ?? "", body.Mobile, ct);
        HttpContext.Audit(new ActivityEvent(ActivityCategory.Auth, "MobileChange", r.Status == 200 ? ActivityOutcome.Success : ActivityOutcome.Failure, "Employee",
            User.FindFirstValue("employeeId"), (r.Status == 200 ? "Mobile number saved: " + ActivityLog.MaskPhone(body.Mobile) : r.Message)));
        return StatusCode(r.Status, new { message = r.Message });
    }

    /// <summary>The user-name check the page made on every key press: { available }.</summary>
    [HttpGet("username-available")]
    public async Task<IActionResult> Available([FromQuery] string? name, CancellationToken ct) => Ok(new { available = await _profile.UserNameAvailableAsync(name, ct) });

    public record UserNameBody(string? UserName);

    /// <summary>btnChangeUsername_Click: 200 { message, userName } or the status and { message }. Sign in again with the new name (the tokens carry the old one).</summary>
    [HttpPut("username")]
    public async Task<IActionResult> ChangeUserName([FromBody] UserNameBody body, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("sub"), out var id)) return Forbid();
        var r = await _profile.ChangeUserNameAsync(id, body.UserName, ct);
        HttpContext.Audit(new ActivityEvent(ActivityCategory.Auth, "UserNameChange", r.Status == 200 ? ActivityOutcome.Success : ActivityOutcome.Failure, "MemberUser",
            id.ToString(), r.Status == 200 ? $"User name changed to \"{body.UserName?.Trim()}\"." : r.Message));
        return StatusCode(r.Status, new { message = r.Message });
    }
}
