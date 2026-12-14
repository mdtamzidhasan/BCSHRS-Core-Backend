using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BCSHRS.Controllers;

/// <summary>Step 10.2: QuickContact.aspx, the public "Help" page (no sign-in). The captcha is the math captcha of the registration (<c>GET api/auth/register/captcha</c>).</summary>
[ApiController]
[Route("api/public/quick-contact")]
[AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
public class PublicQuickContactController : ControllerBase
{
    private readonly QuickContactService _contact;
    public PublicQuickContactController(QuickContactService contact) => _contact = contact;

    public record SendBody(string? UserNameOrEmail, string? PhoneNumber, string? Comment, Guid CaptchaChallengeId, string? CaptchaAnswer);

    /// <summary>ContactButton_Click: 200 { message: "Thanks for query.Our support team will contact you soon." } or the status and { message } of <see cref="QuickContactService.SendAsync"/>.</summary>
    [HttpPost]
    public async Task<IActionResult> Send([FromBody] SendBody body, CancellationToken ct)
    {
        var result = await _contact.SendAsync(body.UserNameOrEmail, body.PhoneNumber, body.Comment, body.CaptchaChallengeId, body.CaptchaAnswer, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        // L8: nobody is signed in: the typed user name (an e-mail masked) names the sender; the comment and the phone number are never logged
        var typed = (body.UserNameOrEmail ?? "").Trim();
        HttpContext.Audit(new ActivityEvent(ActivityCategory.Message, "QuickContact", ActivityLog.OutcomeOf(result.Status), TargetType: "Help",
            Details: $"status={result.Status}; length={(body.Comment ?? "").Length}" + (result.Status >= 400 ? "; message=" + result.Message : ""),
            UserName: typed.Length == 0 ? null : typed.Contains('@') ? ActivityLog.MaskEmail(typed) : typed.Length > 60 ? typed[..60] : typed));
        return StatusCode(result.Status, new { message = result.Message });
    }
}
