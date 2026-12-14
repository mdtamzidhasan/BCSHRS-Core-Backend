using BCSHRS.Security;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BCSHRS.Controllers.Account;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BCSHRS.Controllers.Admin;

public record AdminLoginRequest([Required, StringLength(50)] string CompanyCode, [Required, StringLength(256)] string UserName, [Required, StringLength(256)] string Password);
public record AdminForgotStartRequest([StringLength(256)] string UserName);

/// <summary>
/// Admin (desktop user, HRPack TT_USERS) authentication = the legacy admin/Default.aspx login. Separate from the member login (api/auth): other
/// users, other password hash, the company is part of the login. Every endpoint of the member controller that is not about passwords works the same way.
/// </summary>
[ApiController]
[Route("api/admin/auth")]
public class AdminAuthController : ControllerBase
{
    private readonly AdminAuthService _auth;
    private readonly BCSHRS.Security.PermissionService _permissions;
    private readonly AdminPasswordService _passwords;
    public AdminAuthController(AdminAuthService auth, AdminPasswordService passwords, BCSHRS.Security.PermissionService permissions) { _auth = auth; _passwords = passwords; _permissions = permissions; }

    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();
    private static IActionResult Error(string message) => new BadRequestObjectResult(new { message });

    /// <summary>
    /// 200 Authenticated (tokens; the admin already logged in today), OtpRequired (challengeId + channels; first login of the day) or PasswordExpired
    /// (the password is older than 90 days). 401: wrong login, not approved, locked, no role / expired service period (these also count as an attempt).
    /// </summary>
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp), AccountRateLimit(AccountLimit.AdminLogin)]
    public async Task<IActionResult> Login(AdminLoginRequest r, CancellationToken ct)
    {
        var res = await _auth.LoginAsync(r.CompanyCode, r.UserName, r.Password, Ip, ct);
        return res.Status is LoginStatus.Authenticated or LoginStatus.OtpRequired or LoginStatus.PasswordExpired ? Ok(res) : StatusCode(StatusCodes.Status401Unauthorized, res);
    }

    [HttpPost("otp/send"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> SendOtp(OtpSendRequest r, CancellationToken ct)
    {
        var res = await _auth.SendOtpAsync(r.ChallengeId, r.Channel, ct);
        return res.Ok ? Ok(new { sent = true }) : Error(res.Error!);
    }

    [HttpPost("otp/verify"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> VerifyOtp(OtpVerifyRequest r, CancellationToken ct)
    {
        var (res, tokens) = await _auth.VerifyOtpAsync(r.ChallengeId, r.Code, Ip, ct);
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

    /// <summary>Sign out of all devices: every sign-in of the logged-in admin ends, in every company (as after a password change). 204.</summary>
    [HttpPost("logout-all"), Authorize]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) return Forbid();
        var name = User.FindFirstValue("name");
        if (name is null) return Unauthorized();
        await _auth.LogoutAllAsync(name, User.FindFirstValue("companyCode"), ct);
        return NoContent();
    }

    // ---- password (step 2) -------------------------------------------------------------------------------------------------------------------

    /// <summary>AdminPages/ChangePassword: the logged-in admin sets a new password (current one checked). All logins of the admin end; log in again.</summary>
    [HttpPost("change-password"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest r, CancellationToken ct)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) return Forbid();
        var name = User.FindFirstValue("name");
        if (name is null) return Unauthorized();
        var res = await _passwords.ChangeAsync(name, r.CurrentPassword, r.NewPassword, r.ConfirmPassword, ct);
        return res.Ok ? Ok(new { changed = true }) : Error(res.Error!);
    }

    /// <summary>admin/ResetPassword step 1 (user name). 200: challengeId + channels; 400: the legacy message.</summary>
    [HttpPost("forgot/start"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp), AccountRateLimit(AccountLimit.AdminForgotStart)]
    public async Task<IActionResult> ForgotStart(AdminForgotStartRequest r, CancellationToken ct)
    {
        var res = await _passwords.ForgotStartAsync(r.UserName, ct);
        return res.Result.Ok ? Ok(new { challengeId = res.ChallengeId, channels = res.Channels }) : Error(res.Result.Error!);
    }

    [HttpPost("forgot/send"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> ForgotSend(OtpSendRequest r, CancellationToken ct)
    {
        var res = await _passwords.ForgotSendAsync(r.ChallengeId, r.Channel, ct);
        return res.Ok ? Ok(new { sent = true }) : Error(res.Error!);
    }

    [HttpPost("forgot/verify"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> ForgotVerify(OtpVerifyRequest r, CancellationToken ct)
    {
        var (res, requestId) = await _passwords.ForgotVerifyAsync(r.ChallengeId, r.Code, ct);
        return res.Ok ? Ok(new { resetRequestId = requestId }) : Error(res.Error!);
    }

    /// <summary>admin/ChangePassword?ID= (the reset link): also the way out of a login answered "PasswordExpired" (start the forgot flow first).</summary>
    [HttpPost("reset-password"), AllowAnonymous, EnableRateLimiting(RateLimitingExtensions.PublicIp)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest r, CancellationToken ct)
    {
        var res = await _passwords.ResetAsync(r.ResetRequestId, r.NewPassword, r.ConfirmPassword, ct);
        return res.Ok ? Ok(new { changed = true }) : Error(res.Error!);
    }

    /// <summary>The logged-in admin, and the menu permissions of the role for the company of the token.</summary>
    [HttpGet("me"), Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) return Forbid();
        var name = User.FindFirstValue("name");
        var company = User.FindFirstValue("companyCode");
        if (name is null || company is null) return Unauthorized();
        var info = await _auth.MeAsync(name, company, ct);
        if (info is null) return Unauthorized();

        var menus = (await _permissions.GetMenusAsync(await _permissions.GetRoleIdAsync(name, info.CompanyProfileId, ct) ?? Guid.Empty, ct))
            .Where(m => m.Active || m.CanCreate || m.CanUpdate || m.CanDelete);
        return Ok(new { user = info, menus });
    }
}
