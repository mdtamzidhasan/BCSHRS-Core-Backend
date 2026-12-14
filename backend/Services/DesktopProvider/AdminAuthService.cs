using BCSHRS.Data;
using System.Text.RegularExpressions;
using BCSHRS.Options;
using BCSHRS.Security;
using Microsoft.Extensions.Options;

namespace BCSHRS.Services.DesktopProvider;

public record AdminUserInfo(string UserName, string FullName, string CompanyCode, string Domain, int CompanyProfileId, string Role, string? EmployeeCode, string? Email);
public record AdminTokenResult(string AccessToken, int ExpiresInSeconds, string RefreshToken, int RefreshExpiresInSeconds, AdminUserInfo User);
public record AdminLoginResult(LoginStatus Status, string Message, Guid? ChallengeId = null, IReadOnlyList<ChannelInfo>? Channels = null, AdminTokenResult? Tokens = null);

/// <summary>
/// The admin (desktop user) login of the legacy WebForms app, admin/Default.aspx.cs + admin/VerifyUser.aspx.cs, as an API. The users are the rows of
/// HRPack TT_USERS (not copied anywhere). Source of every rule: docs/LEGACY-AUTH-FLOWS.md (admin section).
///   company code -> company database  ->  user + CryptKci password  ->  mobile number valid  ->  role for the company  ->  service period of the company
///   ->  90-day password expiry (reset page, no login)  ->  first login of the day: OTP (e-mail / mobile of TT_USERS)  ->  tokens.
/// Every failed step after the company check is a wrong-password attempt: lock counter (5 attempts, 20 minutes) and an invalid-credential log row.
/// </summary>
public class AdminAuthService
{
    public const string BadLogin = "Your login information was incorrect. Please try again.";
    public const string NotApprovedMessage = "Your account has not yet been approved by the site's administrators. Please try again later...";
    public const string LockedMessage = "Your account has been locked out because of a maximum number of incorrect login attempts. You will not be able to login until you contact a site administrator and have your account unlocked.";
    public const string InvalidMobile = "Your mobile no is not valid for verification.Please provide valid mobile no to your site administrator.";
    public const string NoRole = "Your user have no role";
    public const string NoRoleForCompany = "Your user have no role to this company.";
    public const string ExpiredMessage = "Your password has expired. Please set a new password.";

    // legacy: admin/Default.aspx.cs mobile check (an OTP destination is required)
    private static readonly Regex MobileRule = new(@"^(?:\+88|01)?(?:\d{11}|\d{13})$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly IDesktopDirectory _desktop;
    private readonly DesktopSessionService _session;
    private readonly LegacySql _sql;
    private readonly OtpService _otp;
    private readonly IMessageSender _sender;
    private readonly TokenService _tokens;
    private readonly SecurityPolicyOptions _policy;
    private readonly OtpOptions _otpOptions;
    private readonly TimeProvider _time;
    private readonly ILogger<AdminAuthService> _log;
    private readonly IActivityLog _activity;

    public AdminAuthService(IDesktopDirectory desktop, DesktopSessionService session, LegacySql sql, OtpService otp, IMessageSender sender, TokenService tokens,
        IOptions<SecurityPolicyOptions> policy, IOptions<OtpOptions> otpOptions, TimeProvider time, ILogger<AdminAuthService> log, IActivityLog activity)
    { _desktop = desktop; _session = session; _sql = sql; _otp = otp; _sender = sender; _tokens = tokens; _policy = policy.Value; _otpOptions = otpOptions.Value; _time = time; _log = log; _activity = activity; }

    // ---- audit log (L3): one row per sign-in step of an admin (TT_USERS); never the password or the code -------------------------------------
    private void Audit(string action, string outcome, string? userName, string? company, string? details, string category = ActivityCategory.Auth) =>
        _activity.Write(new ActivityEvent(category, action, outcome, "AdminUser", userName, details, userName, TokenService.Desktop, company));

    private DateTime LocalNow => _time.GetLocalNow().DateTime;

    private static string MaskEmail(string email) { var at = email.IndexOf('@'); return at <= 0 ? "***" : email[..Math.Min(2, at)] + "***" + email[at..]; }
    private static string MaskMobile(string m) => m.Length <= 3 ? "***" : new string('*', m.Length - 3) + m[^3..];

    private static AdminUserInfo Info(DesktopPrincipal p) =>
        new(p.UserName, p.FullName, p.CompanyCode, p.Domain, p.CompanyProfileId, p.RoleName, p.EmployeeCode, string.IsNullOrEmpty(p.Email) ? null : p.Email);

    private AdminTokenResult Result(TokenPair t, DesktopPrincipal p) =>
        new(t.AccessToken, (int)(t.AccessExpiresUtc - _time.GetUtcNow().UtcDateTime).TotalSeconds, t.RefreshToken,
            (int)(t.RefreshExpiresUtc - _time.GetUtcNow().UtcDateTime).TotalSeconds, Info(p));

    private static AdminLoginResult Fail(string message) => new(LoginStatus.InvalidCredentials, message);

    // ---- login (Default.aspx.cs: LoginUser_Authenticate / LoginUser_LoginError / LoginUser_LoggedIn) -----------------------------------------
    public async Task<AdminLoginResult> LoginAsync(string companyCode, string userName, string password, string? ip, CancellationToken ct = default)
    {
        var res = await LoginCoreAsync(companyCode, userName, password, ip, ct);
        var (user, company) = ((userName ?? "").Trim(), (companyCode ?? "").Trim());
        switch (res.Status)
        {
            case LoginStatus.Authenticated: Audit("Login", ActivityOutcome.Success, res.Tokens?.User.UserName ?? user, company, _otpOptions.Enabled ? "Signed in (second sign-in of the day: no code)." : "Signed in without a code (Otp:Enabled = false)."); break;
            case LoginStatus.OtpRequired: Audit("LoginPassword", ActivityOutcome.Success, user, company, "Password correct; a verification code is required (first sign-in of the day)."); break;
            case LoginStatus.PasswordExpired: Audit("Login", ActivityOutcome.Denied, user, company, "Password expired: a new password must be set."); break;
            case LoginStatus.NotApproved: Audit("Login", ActivityOutcome.Denied, user, company, "Account not approved."); break;
            case LoginStatus.Locked: Audit("Login", ActivityOutcome.Denied, user, company, "Account locked."); break;
            default: Audit("Login", ActivityOutcome.Failure, user, company, res.Message); break;    // the legacy message: wrong login, no role, invalid mobile, service period expired
        }
        return res;
    }

    private async Task<AdminLoginResult> LoginCoreAsync(string companyCode, string userName, string password, string? ip, CancellationToken ct)
    {
        companyCode ??= ""; userName ??= ""; password ??= "";
        var step = await AuthenticateAsync(companyCode, userName, password, ct);
        if (step.Expired) return new AdminLoginResult(LoginStatus.PasswordExpired, ExpiredMessage);
        if (step.Principal is null || step.User is null) return await LoginErrorAsync(companyCode, userName, step.ErrorMessage, ip, ct);

        var p = step.Principal;
        // LoginUser_LoggedIn: the first login of the (server) day needs the OTP page, a later login on the same day does not
        // ... and with the emergency switch Otp:Enabled = false no login needs it (same work as the VerifyOtpAsync success)
        var noOtp = !_otpOptions.Enabled;
        if (noOtp || step.User.LastLoginDate.Date == step.ServerDate.Date)
        {
            if (noOtp) _log.LogWarning("OTP is switched off (Otp:Enabled=false): admin {User} of {Company} logged in without a code.", p.UserName, p.CompanyCode);
            await _desktop.UpdateUserInfoAsync(p.UserName, true, true, _policy.MaxInvalidPasswordAttempts, _policy.PasswordAttemptWindowMinutes, LocalNow, HrpackDesktopDirectory.CurrentMacAddress(), ct);
            var pair = await _tokens.IssueDesktopAsync(p, ip, ct);
            return new AdminLoginResult(LoginStatus.Authenticated, "Login successful.", Tokens: Result(pair, p));
        }

        var challenge = await _otp.CreateDesktopChallengeAsync(p.UserName, p.CompanyCode, ct);
        var channels = new[]
        {
            new ChannelInfo("Email", !string.IsNullOrEmpty(p.Email), string.IsNullOrEmpty(p.Email) ? null : MaskEmail(p.Email)),
            new ChannelInfo("Mobile", !string.IsNullOrEmpty(p.Mobile), string.IsNullOrEmpty(p.Mobile) ? null : MaskMobile(p.Mobile))
        };
        return new AdminLoginResult(LoginStatus.OtpRequired, "A verification code is required.", challenge, channels);
    }

    private record AuthStep(DesktopPrincipal? Principal, DesktopUserRow? User, DateTime ServerDate, string? ErrorMessage, bool Expired = false);

    /// <summary>LoginUser_Authenticate. Principal is null when the login is refused; ErrorMessage then is the legacy Session["ErrorMsg"].</summary>
    private async Task<AuthStep> AuthenticateAsync(string companyCode, string userName, string password, CancellationToken ct)
    {
        var none = new AuthStep(null, null, default, null);
        var encCompany = LegacyPassword.HtmlEncode(companyCode);            // legacy: HtmlEncode(CompanyId.Text)
        var company = await _sql.GetCompanyAsync(encCompany, ct);           // UserManager.GetDomainName
        if (company is null) return none;
        var companyInfo = await _desktop.GetCompanyInfoAsync(company.Value.Domain, encCompany, ct);       // ReportManager.GetCompanyInfo
        if (companyInfo is null) return none;
        var serverDate = await _desktop.GetServerDateAsync(company.Value.Domain, ct);
        var currentSl = serverDate.Year * 100 + serverDate.Month;

        // DesktopProvider.ValidateDesktopUser(HtmlEncode(user), HtmlEncode(password)): hash equal AND not locked. (WebAccess is always true in the legacy:
        // UserDB.FillDataRecordUser converts the column ORDINAL, not the value, to bool.)
        var account = await _desktop.GetUserAsync(LegacyPassword.HtmlEncode(userName), ct);
        if (account is null || account.IsLockedOut || !CryptKci.VerifyDesktopPassword(LegacyPassword.HtmlEncode(password), account.Salt, account.PasswordHash)) return none;

        var usrInfo = await _desktop.GetUserAsync(userName, ct) ?? account;       // UserManager.GetUserInfo(LoginUser.UserName): the raw name
        var mobileOk = false;
        try { mobileOk = MobileRule.IsMatch(usrInfo.Mobile ?? ""); } catch (RegexMatchTimeoutException) { }
        if (!mobileOk) return none with { ErrorMessage = InvalidMobile };

        var roles = await _sql.GetUserRolesAsync(userName, ct);
        if (roles.Count == 0) return none with { ErrorMessage = NoRole };
        var role = roles.FirstOrDefault(r => r.CompanyProfileId == company.Value.Id);
        if (role is null) return none with { ErrorMessage = NoRoleForCompany };

        // service period of the company: valid_from / valid_to are encrypted yyyymm values (a value that does not decrypt to a number counts as expired)
        var key = _policy.DesktopLicenseKey;
        var periodOk = int.TryParse(CryptKci.DecryptHex(companyInfo.ValidFrom, key), out var validFrom)
                       && int.TryParse(CryptKci.DecryptHex(companyInfo.ValidTo, key), out var validTo)
                       && currentSl >= validFrom && currentSl <= validTo;
        if (!periodOk) return none with { ErrorMessage = $"Service period for {companyInfo.CompanyName} has been expired." };

        // password expiry: no login, the user is sent to the reset page (no wrong-password attempt)
        var days = (int)(LocalNow - usrInfo.LastPasswordChangedDate).TotalDays;
        if (days > _policy.PasswordExpiryInDays || usrInfo.LastPasswordChangedDate == DateTime.MinValue) return none with { Expired = true };

        var principal = new DesktopPrincipal(usrInfo.UserName, usrInfo.FullName, companyCode, company.Value.Domain, company.Value.Id,
            role.RoleId, role.RoleName, usrInfo.EmployeeCode, usrInfo.Email ?? "", usrInfo.Mobile ?? "");
        return new AuthStep(principal, usrInfo, serverDate, null);
    }

    /// <summary>LoginUser_LoginError: the message and, for a real wrong login, the lock counter + the invalid-credential log row.</summary>
    private async Task<AdminLoginResult> LoginErrorAsync(string companyCode, string userName, string? errorMessage, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(companyCode)) return Fail(BadLogin);
        var company = await _sql.GetCompanyAsync(companyCode, ct);
        if (company is null) return Fail(BadLogin);
        if (await _desktop.GetCompanyInfoAsync(company.Value.Domain, companyCode, ct) is null) return Fail(BadLogin);

        var user = await _desktop.GetUserAsync(userName, ct);                 // DesktopProvider.GetUser
        if (user is null) return Fail(BadLogin);
        if (!user.IsApproved) return new AdminLoginResult(LoginStatus.NotApproved, NotApprovedMessage);
        if (user.IsLockedOut) return new AdminLoginResult(LoginStatus.Locked, LockedMessage);

        var max = _policy.MaxInvalidPasswordAttempts;
        var message = errorMessage != null
            ? $"{errorMessage}. {max} unsuccessful login attempts will block the user."
            : $"Your login information was incorrect.{max} unsuccessful login attempts will block the user.";

        var encUser = LegacyPassword.HtmlEncode(userName);
        await _desktop.UpdateUserInfoAsync(encUser, false, false, max, _policy.PasswordAttemptWindowMinutes, LocalNow, HrpackDesktopDirectory.CurrentMacAddress(), ct);
        await _desktop.LogInvalidCredentialAsync(company.Value.Domain, encUser, ip, ct);      // the typed password is not logged
        return Fail(message);
    }

    // ---- OTP (VerifyUser.aspx.cs) ----------------------------------------------------------------------------------------------------------
    public async Task<OpResult> SendOtpAsync(Guid challengeId, string channel, CancellationToken ct = default)
    {
        var res = await SendOtpCoreAsync(challengeId, channel, ct);
        var ch = await _otp.PeekAsync(challengeId, ct);
        Audit("OtpSend", res.Ok ? ActivityOutcome.Success : ActivityOutcome.Failure, ch?.DesktopUser, ch?.DesktopCompany, $"Sign-in code by {channel}" + (res.Ok ? "." : ": " + res.Error));
        return res;
    }

    private async Task<OpResult> SendOtpCoreAsync(Guid challengeId, string channel, CancellationToken ct)
    {
        var ch = await _otp.GetActiveAsync(challengeId, OtpService.Admin, ct);
        if (ch?.DesktopUser is null) return new OpResult(false, OtpService.ExpiredMessage);
        var user = await _desktop.GetUserAsync(ch.DesktopUser, ct);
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
            _log.LogError(ex, "Sending the admin verification code failed ({Channel}).", channel);
            return new OpResult(false, AuthService.SendFailed);
        }
    }

    public async Task<(OpResult Result, AdminTokenResult? Tokens)> VerifyOtpAsync(Guid challengeId, string code, string? ip, CancellationToken ct = default)
    {
        var (res, ch) = await _otp.VerifyChallengeAsync(challengeId, OtpService.Admin, code, ct);
        if (!res.Ok || ch?.DesktopUser is null)
        {
            var who = await _otp.PeekAsync(challengeId, ct);
            Audit("OtpVerify", ActivityOutcome.Failure, who?.DesktopUser, who?.DesktopCompany, "Sign-in code: " + (res.Error ?? "no admin on the challenge"));
            return (res, null);                                              // unchanged answer
        }

        var p = await _session.ResolveAsync(ch.DesktopUser, ch.DesktopCompany ?? "", ct);
        if (p is null)
        {
            Audit("Login", ActivityOutcome.Denied, ch.DesktopUser, ch.DesktopCompany, "Right code, but the admin can no longer sign in (no role, locked or removed).");
            return (new OpResult(false, OtpService.ExpiredMessage), null);
        }

        // VerifyUser.aspx.cs after the right code: UpdateDesktopUserInfo(IsPasswordCorrect, UpdateLastLoginActivityDate)
        await _desktop.UpdateUserInfoAsync(p.UserName, true, true, _policy.MaxInvalidPasswordAttempts, _policy.PasswordAttemptWindowMinutes, LocalNow, HrpackDesktopDirectory.CurrentMacAddress(), ct);
        var pair = await _tokens.IssueDesktopAsync(p, ip, ct);
        Audit("Login", ActivityOutcome.Success, p.UserName, p.CompanyCode, "Signed in with the verification code.");
        return (new OpResult(true), Result(pair, p));
    }

    // ---- tokens ---------------------------------------------------------------------------------------------------------------------------
    public async Task<AdminTokenResult?> RefreshAsync(string refreshToken, string? ip, CancellationToken ct = default)
    {
        var (pair, p) = await _tokens.RefreshDesktopAsync(refreshToken, ip, ct);
        return pair is null || p is null ? null : Result(pair, p);
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken ct = default)
    {
        if (await _tokens.RevokeAsync(refreshToken, ct) is { } who) Audit("Logout", ActivityOutcome.Success, who.UserName, who.CompanyCode, "Signed out.");
    }

    /// <summary>"Sign out of all devices" (new, the legacy had none): ends every sign-in of the admin, in every company (the same as after a password change). An access token already given still works until it ends.</summary>
    public async Task LogoutAllAsync(string userName, string? companyCode, CancellationToken ct = default)
    {
        await _tokens.RevokeAllDesktopAsync(userName, ct);
        Audit("LogoutAll", ActivityOutcome.Success, userName, companyCode, "Signed out of all devices.");
    }

    public async Task<AdminUserInfo?> MeAsync(string userName, string companyCode, CancellationToken ct = default)
    {
        var p = await _session.ResolveAsync(userName, companyCode, ct);
        return p is null ? null : Info(p);
    }
}
