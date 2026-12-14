using BCSHRS.Data;
using BCSHRS.Security;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BCSHRS.Controllers.Account;

[ApiController]
[Route("api/auth/verify-email")]
[AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
public class EmailVerificationController : ControllerBase
{
    private readonly IRegistrationService _registration;

    public EmailVerificationController(IRegistrationService registration) => _registration = registration;

    [HttpGet]
    public async Task<IActionResult> Confirm([Required] Guid userId, [FromQuery, Required] string token, CancellationToken ct)
    {
        var result = await _registration.ConfirmEmailAsync(userId, token, ct);
        HttpContext.Audit(new ActivityEvent(ActivityCategory.Auth, "EmailVerify", result.Ok ? ActivityOutcome.Success : ActivityOutcome.Failure, "MemberUser", userId.ToString(),
            result.Ok ? "E-mail verified; the account is active." : result.Error, UserType: TokenService.Member));
        return result.Ok ? Ok(new { verified = true, message = "Your account has been verified and is now active." })
            : BadRequest(new { message = result.Error });
    }
}
