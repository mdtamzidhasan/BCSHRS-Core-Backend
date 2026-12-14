using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BCSHRS.Controllers.Account;

public record LoginRequest([Required, StringLength(256)] string UserName, [Required, StringLength(256)] string Password);
public record OtpSendRequest([Required] Guid ChallengeId, [Required] string Channel);
public record OtpVerifyRequest([Required] Guid ChallengeId, [Required, StringLength(20)] string Code);
public record RefreshRequest([Required] string RefreshToken);
public record ChangePasswordRequest([Required, StringLength(256)] string CurrentPassword, [Required, StringLength(256)] string NewPassword, [Required, StringLength(256)] string ConfirmPassword);
public record ForgotStartRequest([StringLength(256)] string UserNameOrEmail);
public record ResetPasswordRequest([Required] Guid ResetRequestId, [Required, StringLength(256)] string NewPassword, [Required, StringLength(256)] string ConfirmPassword);

/// <summary>Member (employee) authentication. See docs/LEGACY-AUTH-FLOWS.md for the legacy behaviour behind every endpoint.</summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AuthService _auth;
    private readonly PermissionService _permissions;
    public AuthController(AuthService auth, PermissionService permissions) { _auth = auth; _permissions = permissions; }

    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();
    private static IActionResult Error(string message) => new BadRequestObjectResult(new { message });

    /// <summary>Step 1. 200: OtpRequired (challengeId + channels), PasswordExpired (resetRequestId) or, only when Otp:Enabled = false, Authenticated (tokens). 401: wrong login / not approved / locked.</summary>
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp), AccountRateLimit(AccountLimit.MemberLogin)]
    public async Task<IActionResult> Login(LoginRequest r, CancellationToken ct)
    {
        var res = await _auth.LoginAsync(r.UserName, r.Password, Ip, ct);
        return res.Status is LoginStatus.OtpRequired or LoginStatus.PasswordExpired or LoginStatus.Authenticated ? Ok(res) : StatusCode(StatusCodes.Status401Unauthorized, res);
    }

    /// <summary>Step 2: send the code by "Email" (the account's e-mail) or "Mobile" (the employee's mobile).</summary>
    [HttpPost("otp/send"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> SendOtp(OtpSendRequest r, CancellationToken ct)
    {
        var res = await _auth.SendLoginOtpAsync(r.ChallengeId, r.Channel, ct);
        return res.Ok ? Ok(new { sent = true }) : Error(res.Error!);
    }

    /// <summary>Step 3: right code -> access + refresh token.</summary>
    [HttpPost("otp/verify"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> VerifyOtp(OtpVerifyRequest r, CancellationToken ct)
    {
        var (res, tokens) = await _auth.VerifyLoginOtpAsync(r.ChallengeId, r.Code, Ip, ct);
        return res.Ok ? Ok(tokens) : Error(res.Error!);
    }

    [HttpPost("refresh"), AllowAnonymous]
    public async Task<IActionResult> Refresh(RefreshRequest r, CancellationToken ct)
    {
        var tokens = await _auth.RefreshAsync(r.RefreshToken, Ip, ct);
        return tokens is null ? Unauthorized(new { message = TokenService.InvalidRefresh }) : Ok(tokens);
    }

    [HttpPost("logout"), AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshRequest r, CancellationToken ct) { await _auth.LogoutAsync(r.RefreshToken, ct); return NoContent(); }

    /// <summary>Sign out of all devices: every sign-in of the logged-in member ends (all browsers, tabs, phones). 204.</summary>
    [HttpPost("logout-all"), Authorize]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        if (User.FindFirstValue("userType") != TokenService.Member || !Guid.TryParse(User.FindFirstValue("sub"), out var id)) return Forbid();
        await _auth.LogoutAllAsync(id, User.FindFirstValue("name"), User.FindFirstValue("companyCode"), ct);
        return NoContent();
    }

    /// <summary>The logged-in user, and the menu permissions of the user's role in the company of the token (for the React menu).</summary>
    [HttpGet("me"), Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("sub"), out var id)) return Unauthorized();
        var info = await _auth.MeAsync(id);
        if (info is null) return Unauthorized();

        object? menus = null;
        if (int.TryParse(User.FindFirstValue("companyProfileId"), out var company))
        {
            var roleId = await _permissions.GetRoleIdAsync(info.UserName, company, ct);
            if (roleId != null) menus = (await _permissions.GetMenusAsync(roleId.Value, ct)).Where(m => m.Active || m.CanCreate || m.CanUpdate || m.CanDelete);
        }
        return Ok(new { user = info, menus });
    }

    [HttpPost("change-password"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest r, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("sub"), out var id)) return Unauthorized();
        var res = await _auth.ChangePasswordAsync(id, r.CurrentPassword, r.NewPassword, r.ConfirmPassword, ct);
        return res.Ok ? Ok(new { changed = true, message = "Your password has been changed. Please login again." }) : Error(res.Error!);
    }

    // ---- forgot password ------------------------------------------------------------------------------------------------------------------
    [HttpPost("forgot/start"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp), AccountRateLimit(AccountLimit.MemberForgotStart)]
    public async Task<IActionResult> ForgotStart(ForgotStartRequest r, CancellationToken ct)
    {
        var res = await _auth.ForgotStartAsync(r.UserNameOrEmail, ct);
        return res.Result.Ok ? Ok(new { challengeId = res.ChallengeId, channels = res.Channels }) : Error(res.Result.Error!);
    }

    [HttpPost("forgot/send"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> ForgotSend(OtpSendRequest r, CancellationToken ct)
    {
        var res = await _auth.ForgotSendAsync(r.ChallengeId, r.Channel, ct);
        return res.Ok ? Ok(new { sent = true }) : Error(res.Error!);
    }

    [HttpPost("forgot/verify"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> ForgotVerify(OtpVerifyRequest r, CancellationToken ct)
    {
        var (res, requestId) = await _auth.ForgotVerifyAsync(r.ChallengeId, r.Code, ct);
        return res.Ok ? Ok(new { resetRequestId = requestId }) : Error(res.Error!);
    }

    /// <summary>Used by both the forgot-password flow and the expired-password login (resetRequestId from either).</summary>
    [HttpPost("reset-password"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest r, CancellationToken ct)
    {
        var res = await _auth.ResetPasswordAsync(r.ResetRequestId, r.NewPassword, r.ConfirmPassword, ct);
        return res.Ok ? Ok(new { changed = true }) : Error(res.Error!);
    }
}
