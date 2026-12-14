using BCSHRS.Data;
using BCSHRS.Options;
using BCSHRS.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BCSHRS.Services.DesktopProvider;

public record AdminForgotStartResult(OpResult Result, Guid? ChallengeId = null, IReadOnlyList<ChannelInfo>? Channels = null);

/// <summary>
/// Password of an admin (desktop user, HRPack TT_USERS): the three legacy pages
///   AdminPages/ChangePassword.aspx   (logged in)                                         -> ChangeAsync
///   admin/ResetPassword.aspx         (user name -> code by e-mail / SMS -> reset link)   -> ForgotStartAsync / ForgotSendAsync / ForgotVerifyAsync
///   admin/ChangePassword.aspx?ID=    (the reset link: new password)                      -> ResetAsync
/// and DesktopProvider.ChangeDesktopPassword(New). The hash is the CryptKci one of the desktop software (no Identity hash: TT_USERS is shared with the
/// desktop application). Source of every rule: docs/MIGRATION-STEPS.md (step 2).
/// </summary>
public class AdminPasswordService
{
    // legacy messages (typos included)
    public const string EmptyUserName = "User name  should not be empty.";
    public const string InvalidUserName = "Plesae proveide valid user name.";
    public const string ComplexRequired = "Complex Password Required.";
    public const string SessionInvalid = "Session is not valid.";

    private readonly IDesktopDirectory _desktop;
    private readonly IdpDbContext _ctx;
    private readonly OtpService _otp;
    private readonly IMessageSender _sender;
    private readonly TokenService _tokens;
    private readonly SecurityPolicyOptions _policy;
    private readonly TimeProvider _time;
    private readonly ILogger<AdminPasswordService> _log;
    private readonly IActivityLog _activity;

    public AdminPasswordService(IDesktopDirectory desktop, IdpDbContext ctx, OtpService otp, IMessageSender sender, TokenService tokens,
        IOptions<SecurityPolicyOptions> policy, TimeProvider time, ILogger<AdminPasswordService> log, IActivityLog activity)
    { _desktop = desktop; _ctx = ctx; _otp = otp; _sender = sender; _tokens = tokens; _policy = policy.Value; _time = time; _log = log; _activity = activity; }

    // ---- audit log (L3): admin password changes and the forgot-password steps; never a password or a code -------------------------------------
    private void Audit(string action, OpResult res, string? userName, string? company, string success) =>
        _activity.Write(new ActivityEvent(ActivityCategory.Auth, action, res.Ok ? ActivityOutcome.Success : ActivityOutcome.Failure, "AdminUser", userName,
            res.Ok ? success : res.Error, userName, TokenService.Desktop, company));

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;
    private static string MaskEmail(string email) { var at = email.IndexOf('@'); return at <= 0 ? "***" : email[..Math.Min(2, at)] + "***" + email[at..]; }
    private static string MaskMobile(string m) => m.Length <= 3 ? "***" : new string('*', m.Length - 3) + m[^3..];

    // ---- the change itself (DesktopProvider.ChangeDesktopPassword) ---------------------------------------------------------------------------
    /// <summary>
    /// Hash with the user's own salt (the legacy never changes it), refuse a password found in the last 8 of TT_Passwd_Log, then TT_USERS.passw +
    /// passw_change_date + a log row. The typed password is hashed as typed (the legacy change pages do not HtmlEncode it).
    /// </summary>
    private async Task<OpResult> ApplyAsync(DesktopUserRow user, string newPassword, CancellationToken ct)
    {
        var hash = CryptKci.DesktopPasswordHash(newPassword, user.Salt);
        foreach (var (password, _) in await _desktop.GetPasswordLogsAsync(user.UserName, ct))
            if (string.CompareOrdinal(hash, password) == 0) return new OpResult(false, PasswordRules.Repeated);
        await _desktop.ChangePasswordAsync(user.UserName, hash, user.Salt, ct);
        await _tokens.RevokeAllDesktopAsync(user.UserName, ct);        // legacy: the session of the page was cleared, the admin has to log in again
        return new OpResult(true);
    }

    // ---- logged in: AdminPages/ChangePassword ------------------------------------------------------------------------------------------------
    public async Task<OpResult> ChangeAsync(string userName, string currentPassword, string newPassword, string confirm, CancellationToken ct = default)
    {
        var res = await ChangeCoreAsync(userName, currentPassword, newPassword, confirm, ct);
        Audit("PasswordChange", res, userName, null, "Password changed; every sign-in of the admin was ended.");
        return res;
    }

    private async Task<OpResult> ChangeCoreAsync(string userName, string currentPassword, string newPassword, string confirm, CancellationToken ct)
    {
        var user = await _desktop.GetUserAsync(userName, ct);
        if (user is null) return new OpResult(false, SessionInvalid);

        // the legacy page asks the typed current password through an ajax call (DesktopProvider.ValidateDesktopUser: hash equal and not locked) but the
        // postback does not check it again; the API checks it itself
        if (user.IsLockedOut || !CryptKci.VerifyDesktopPassword(currentPassword ?? "", user.Salt, user.PasswordHash)) return new OpResult(false, PasswordService.WrongCurrent);

        if (!PasswordRules.MeetsPageRule(newPassword ?? "")) return new OpResult(false, ComplexRequired);
        if (newPassword != confirm) return new OpResult(false, PasswordService.ConfirmMismatch);       // legacy: client-side validator of the ChangePassword control
        return await ApplyAsync(user, newPassword!, ct);
    }

    // ---- forgot password: admin/ResetPassword.aspx wizard ----------------------------------------------------------------------------------
    /// <summary>
    /// Step 1. Legacy RecoverPasswordManager.GetMobile + the page: the user must exist, be approved, not locked, and have an e-mail AND a mobile number;
    /// every other case shows the same message (the page ignores the reason).
    /// </summary>
    public async Task<AdminForgotStartResult> ForgotStartAsync(string userName, CancellationToken ct = default)
    {
        var res = await ForgotStartCoreAsync(userName, ct);
        Audit("ForgotPasswordStart", res.Result, (userName ?? "").Trim(), null, "Forgot password started.");
        return res;
    }

    private async Task<AdminForgotStartResult> ForgotStartCoreAsync(string userName, CancellationToken ct)
    {
        var input = LegacyPassword.CheckScript(LegacyPassword.HtmlEncode(userName ?? ""));     // legacy: HtmlEncode, then the script-tag regex
        if (string.IsNullOrEmpty(input)) return new AdminForgotStartResult(new OpResult(false, EmptyUserName));

        var user = await _desktop.GetUserAsync(input, ct);
        if (user is null || user.IsLockedOut || !user.IsApproved || string.IsNullOrEmpty(user.Email) || string.IsNullOrEmpty(user.Mobile))
            return new AdminForgotStartResult(new OpResult(false, InvalidUserName));

        var challenge = await _otp.CreateDesktopChallengeAsync(user.UserName, null, ct, OtpService.AdminForgot);
        var channels = new[] { new ChannelInfo("Email", true, MaskEmail(user.Email)), new ChannelInfo("Mobile", true, MaskMobile(user.Mobile)) };
        return new AdminForgotStartResult(new OpResult(true), challenge, channels);
    }

    /// <summary>Step 2: the code goes to the e-mail / mobile stored in TT_USERS (never to an address sent by the client).</summary>
    public async Task<OpResult> ForgotSendAsync(Guid challengeId, string channel, CancellationToken ct = default)
    {
        var res = await ForgotSendCoreAsync(challengeId, channel, ct);
        var who = await _otp.PeekAsync(challengeId, ct);
        _activity.Write(new ActivityEvent(ActivityCategory.Auth, "OtpSend", res.Ok ? ActivityOutcome.Success : ActivityOutcome.Failure, "AdminUser", who?.DesktopUser,
            $"Forgot-password code by {channel}" + (res.Ok ? "." : ": " + res.Error), who?.DesktopUser, TokenService.Desktop));
        return res;
    }

    private async Task<OpResult> ForgotSendCoreAsync(Guid challengeId, string channel, CancellationToken ct)
    {
        var ch = await _otp.GetActiveAsync(challengeId, OtpService.AdminForgot, ct);
        var user = ch?.DesktopUser is null ? null : await _desktop.GetUserAsync(ch.DesktopUser, ct);
        if (user is null) return new OpResult(false, OtpService.ExpiredMessage);

        var isEmail = string.Equals(channel, "Email", StringComparison.OrdinalIgnoreCase);
        if (!isEmail && !string.Equals(channel, "Mobile", StringComparison.OrdinalIgnoreCase)) return new OpResult(false, "Unknown channel.");
        var destination = isEmail ? user.Email : user.Mobile;
        if (string.IsNullOrEmpty(destination)) return new OpResult(false, isEmail ? AuthService.NoEmail : AuthService.NoMobile);

        var (code, sendError) = await _otp.PrepareCodeAsync(challengeId, isEmail ? "Email" : "Mobile", ct);
        if (code is null) return new OpResult(false, sendError);
        try
        {
            if (isEmail) await _sender.SendEmailAsync(destination, "BCS :: Account Verification Code", $"Your account verification code: {code}", ct);
            else await _sender.SendSmsAsync(destination, $"Your verification code: {code}", ct);
            return new OpResult(true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Sending the admin password-reset code failed ({Channel}).", channel);
            return new OpResult(false, AuthService.SendFailed);
        }
    }

    /// <summary>Step 3: right code -> a reset request (valid 30 minutes, once). The legacy mailed a link with its id; the id is returned instead.</summary>
    public async Task<(OpResult Result, Guid? ResetRequestId)> ForgotVerifyAsync(Guid challengeId, string code, CancellationToken ct = default)
    {
        var (res, ch) = await _otp.VerifyChallengeAsync(challengeId, OtpService.AdminForgot, code, ct);
        if (!res.Ok || ch?.DesktopUser is null)
        {
            var who = await _otp.PeekAsync(challengeId, ct);
            _activity.Write(new ActivityEvent(ActivityCategory.Auth, "OtpVerify", ActivityOutcome.Failure, "AdminUser", who?.DesktopUser,
                "Forgot-password code: " + (res.Error ?? "no admin on the challenge"), who?.DesktopUser, TokenService.Desktop));
            return (res, null);
        }
        Audit("OtpVerify", res, ch.DesktopUser, null, "Forgot-password code correct; the admin may set a new password.");

        var request = new AdminPasswordResetRequest { UserName = ch.DesktopUser, SessionId = Guid.NewGuid(), RequestDate = UtcNow };
        _ctx.AdminPasswordResetRequests.Add(request);
        await _ctx.SaveChangesAsync(ct);
        return (new OpResult(true), request.SessionId);
    }

    // ---- the reset link: admin/ChangePassword.aspx?ID= ---------------------------------------------------------------------------------------
    public async Task<OpResult> ResetAsync(Guid resetRequestId, string newPassword, string confirm, CancellationToken ct = default)
    {
        var res = await ResetCoreAsync(resetRequestId, newPassword, confirm, ct);
        var who = await _ctx.AdminPasswordResetRequests.AsNoTracking().Where(r => r.SessionId == resetRequestId).Select(r => r.UserName).FirstOrDefaultAsync(ct);
        Audit("PasswordReset", res, who, null, "New password set (forgot password); every sign-in of the admin was ended.");
        return res;
    }

    private async Task<OpResult> ResetCoreAsync(Guid resetRequestId, string newPassword, string confirm, CancellationToken ct)
    {
        var req = await _ctx.AdminPasswordResetRequests.AsNoTracking().SingleOrDefaultAsync(r => r.SessionId == resetRequestId, ct);
        if (req is null) return new OpResult(false, AuthService.TokenInvalid);
        if (req.IsUsed) return new OpResult(false, AuthService.TokenAlreadyUsed);
        if ((UtcNow - req.RequestDate).TotalMinutes > _policy.ResetRequestValidMinutes) return new OpResult(false, AuthService.TokenExpired);

        // page rule: complex AND the two entries equal, one message for both (legacy)
        if (!PasswordRules.MeetsPageRule(newPassword ?? "") || newPassword != confirm) return new OpResult(false, ComplexRequired);

        var user = await _desktop.GetUserAsync(req.UserName, ct);
        if (user is null) return new OpResult(false, SessionInvalid);

        // the request is used up first, so two parallel calls cannot both change the password; it is given back when the change does not happen
        var claimed = await _ctx.AdminPasswordResetRequests.Where(r => r.Id == req.Id && !r.IsUsed).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsUsed, true), ct);
        if (claimed != 1) return new OpResult(false, AuthService.TokenAlreadyUsed);
        try
        {
            var res = await ApplyAsync(user, newPassword!, ct);
            if (!res.Ok) await _ctx.AdminPasswordResetRequests.Where(r => r.Id == req.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsUsed, false), ct);
            return res;
        }
        catch
        {
            await _ctx.AdminPasswordResetRequests.Where(r => r.Id == req.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.IsUsed, false), CancellationToken.None);
            throw;
        }
    }
}
