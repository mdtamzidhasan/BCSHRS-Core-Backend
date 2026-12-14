using BCSHRS.Data;
using BCSHRS.Security;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BCSHRS.Controllers.Account;

public record RegistrationRequest(
    [Required, StringLength(120)] string UserName,
    [Required, StringLength(20)] string EmployeeId,
    [Required, StringLength(20)] string CompanyCode,
    [Required, StringLength(100)] string Email,
    [Required, StringLength(15, MinimumLength = 8)] string Password,
    [Required, StringLength(15, MinimumLength = 8)] string ConfirmPassword,
    [Required] Guid CaptchaChallengeId,
    [Required, StringLength(3)] string CaptchaAnswer,
    [Required] bool? AcceptTerms);

[ApiController]
[Route("api/auth/register")]
[AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
public class RegisterController : ControllerBase
{
    private readonly IRegistrationService _registration;
    private readonly MathCaptchaService _captcha;

    public RegisterController(IRegistrationService registration, MathCaptchaService captcha)
    {
        _registration = registration;
        _captcha = captcha;
    }

    [HttpGet("captcha")]
    public IActionResult Captcha() => Ok(_captcha.Create());

    [HttpPost, AccountRateLimit(AccountLimit.Register)]
    public async Task<IActionResult> Register(RegistrationRequest request, CancellationToken ct)
    {
        var result = await _registration.RegisterAsync(
            request.UserName,
            request.EmployeeId,
            request.CompanyCode,
            request.Email,
            request.Password,
            request.ConfirmPassword,
            request.CaptchaChallengeId,
            request.CaptchaAnswer,
            request.AcceptTerms == true,
            ct);

        // audit log (L3): the typed user name / company, the e-mail masked; never the password
        HttpContext.Audit(new ActivityEvent(ActivityCategory.Auth, "Register", result.Ok ? ActivityOutcome.Success : ActivityOutcome.Failure, "MemberUser", request.UserName,
            (result.Ok ? "Account created; e-mail verification sent" : result.Error) + $" (employee {request.EmployeeId}, e-mail {ActivityLog.MaskEmail(request.Email)}).",
            request.UserName, TokenService.Member, request.CompanyCode));

        if (!result.Ok)
        {
            var status = result.EmailDeliveryFailed ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status400BadRequest;
            return StatusCode(status, new { message = result.Error });
        }

        return Accepted(new { created = true, verificationRequired = true, message = "Account created. Verify your e-mail before logging in." });
    }
}
