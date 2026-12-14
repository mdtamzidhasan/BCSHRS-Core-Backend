using System.Text.RegularExpressions;
using BCSHRS.Data;
using BCSHRS.Options;
using BCSHRS.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BCSHRS.Services.CustomMembershipProvider;

public enum LoginStatus { OtpRequired, PasswordExpired, InvalidCredentials, NotApproved, Locked, Authenticated }
public record ChannelInfo(string Channel, bool Available, string? Masked);
public record LoginResult(LoginStatus Status, string Message, Guid? ChallengeId = null, IReadOnlyList<ChannelInfo>? Channels = null, Guid? ResetRequestId = null, TokenResult? Tokens = null);
public record AuthUserInfo(Guid Id, string UserName, string? Email, string? CompanyCode, string? Domain, string? EmployeeId, string[] Roles);
public record TokenResult(string AccessToken, int ExpiresInSeconds, string RefreshToken, int RefreshExpiresInSeconds, AuthUserInfo User);
public record ForgotStartResult(OpResult Result, Guid? ChallengeId = null, IReadOnlyList<ChannelInfo>? Channels = null);

/// <summary>
/// The member (employee) login of the legacy WebForms app, as an API. Source of every rule: docs/LEGACY-AUTH-FLOWS.md.
///   password  ->  approved / not locked  ->  employee JobStatus "Active" (company database)  ->  90-day expiry (reset page, no OTP)
///   ->  OTP (every login)  ->  tokens.
/// Desktop (admin / employer) users are not handled here: they stay in HRPack TT_USERS and are not part of this API yet.
/// </summary>
public class AuthService
{
    // legacy texts (Default.aspx.cs)
    public const string BadLogin = "Your login information was incorrect. Please try again.";
    public const string BadPassword = "Your login information was incorrect. Please try again. Five invalid attempts will block your user. If you forgot your password click reset password link.";
    public const string NotApprovedMessage = "Your account has not yet been approved by the site's administrators.";
    public const string LockedMessage = "Your account has been locked out because of a maximum number of incorrect login attempts.";
    public const string ExpiredMessage = "Your password has expired. Please set a new password.";
    public const string SendFailed = "Verification code Send fail Please try again.";
    public const string NoEmail = "You have no email address.";
    public const string NoMobile = "You have no mobile number.";
    public const string InvalidUserOrEmail = "Please provide valid user name or email.";
    public const string EmptyUserOrEmail = "User name or email should not be empty.";
    public const string TokenAlreadyUsed = "This token has already been used.";
    public const string TokenExpired = "Session time expired. Try again from the beginning.";
    public const string TokenInvalid = "This token is not valid.";
    public const string SessionInvalid = "Session is not valid.";

    // legacy IsValidEmail (RecoverPasswordManager.cs:35)
    private static readonly Regex EmailRule = new(@"^([\w-\.]+)@((\[[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.)|(([\w-]+\.)+))([a-zA-Z]{2,4}|[0-9]{1,3})(\]?)$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly IdpDbContext _ctx;
    private readonly IdentityUserManager _users;
    private readonly LegacySql _sql;
    private readonly IEmployeeDirectory _employees;
    private readonly OtpService _otp;
    private readonly IMessageSender _sender;
    private readonly TokenService _tokens;
    private readonly PasswordService _passwords;
    private readonly SecurityPolicyOptions _policy;
    private readonly JwtOptions _jwt;
    private readonly OtpOptions _otpOptions;
    private readonly TimeProvider _time;
    private readonly ILogger<AuthService> _log;
    private readonly IActivityLog _activity;

    public AuthService(IdpDbContext ctx, IdentityUserManager users, LegacySql sql, IEmployeeDirectory employees, OtpService otp, IMessageSender sender,
        TokenService tokens, PasswordService passwords, IOptions<SecurityPolicyOptions> policy, IOptions<JwtOptions> jwt, IOptions<OtpOptions> otpOptions,
        TimeProvider time, ILogger<AuthService> log, IActivityLog activity)
    {
        _ctx = ctx; _users = users; _sql = sql; _employees = employees; _otp = otp; _sender = sender; _tokens = tokens; _passwords = passwords;
        _policy = policy.Value; _jwt = jwt.Value; _otpOptions = otpOptions.Value; _time = time; _log = log; _activity = activity;
    }

    // ---- audit log (L3): one row per sign-in step; never the password or the code ------------------------------------------------------
    private void Audit(string action, string outcome, string? userName, string? company, string? details, string category = ActivityCategory.Auth) =>
        _activity.Write(new ActivityEvent(category, action, outcome, "MemberUser", userName, details, userName, TokenService.Member, company));

    /// <summary>The member of a challenge (for the audit row of an OTP step that failed before the user was known).</summary>
    private async Task<AppUser?> ChallengeUserAsync(Guid challengeId, CancellationToken ct) =>
        await _otp.PeekAsync(challengeId, ct) is { UserId: { } id } ? await _users.FindByIdAsync(id.ToString()) : null;

    private DateTime LocalNow => _time.GetLocalNow().DateTime;       // the legacy columns hold server local time

    // ---- helpers --------------------------------------------------------------------------------------------------------------------------
    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        return at <= 0 ? "***" : email[..Math.Min(2, at)] + "***" + email[at..];
    }
    private static string MaskMobile(string mobile) => mobile.Length <= 3 ? "***" : new string('*', mobile.Length - 3) + mobile[^3..];

    /// <summary>The company (profile id + domain) and the employee record of a user; null when the user has no company/employee.</summary>
    private async Task<(int CompanyProfileId, string Domain, EmployeeInfo? Employee)?> ResolveEmployeeAsync(AppUser user, bool contact, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(user.CompanyId) || string.IsNullOrEmpty(user.EmployeeId)) return null;
        var company = await _sql.GetCompanyAsync(user.CompanyId, ct);
        if (company is null) return null;
        var emp = contact
            ? await _employees.GetContactAsync(company.Value.Domain, user.CompanyId, user.EmployeeId, ct)
            : await _employees.GetDetailsAsync(company.Value.Domain, user.CompanyId, user.EmployeeId, ct);
        return (company.Value.Id, company.Value.Domain, emp);
    }

    private async Task<AuthUserInfo> InfoAsync(AppUser user)
    {
        var company = string.IsNullOrEmpty(user.CompanyId) ? null : await _sql.GetCompanyAsync(user.CompanyId);
        return new AuthUserInfo(user.Id, user.UserName ?? "", user.Email, user.CompanyId, company?.Domain, user.EmployeeId, (await _users.GetRolesAsync(user)).ToArray());
    }

    private async Task<TokenResult> ToResultAsync(TokenPair p, AppUser user) =>
        new(p.AccessToken, (int)(p.AccessExpiresUtc - _time.GetUtcNow().UtcDateTime).TotalSeconds, p.RefreshToken,
            (int)(p.RefreshExpiresUtc - _time.GetUtcNow().UtcDateTime).TotalSeconds, await InfoAsync(user));

    // ---- login ------------------------------------------------------------------------------------------------------------------------------
    public async Task<LoginResult> LoginAsync(string userName, string password, string? ip, CancellationToken ct = default)
    {
        var res = await LoginCoreAsync(userName, password, ip, ct);
        var typed = (userName ?? "").Trim();
        var company = res.Tokens?.User.CompanyCode;
        switch (res.Status)
        {
            case LoginStatus.Authenticated: Audit("Login", ActivityOutcome.Success, res.Tokens?.User.UserName ?? typed, company, "Signed in without a code (Otp:Enabled = false)."); break;
            case LoginStatus.OtpRequired: Audit("LoginPassword", ActivityOutcome.Success, typed, null, "Password correct; a verification code is required."); break;
            case LoginStatus.PasswordExpired: Audit("Login", ActivityOutcome.Denied, typed, null, "Password expired: a new password must be set."); break;
            case LoginStatus.NotApproved: Audit("Login", ActivityOutcome.Denied, typed, null, "Account not approved."); break;
            case LoginStatus.Locked: Audit("Login", ActivityOutcome.Denied, typed, null, "Account locked."); break;
            default: Audit("Login", ActivityOutcome.Failure, typed, null, res.Message == BadLogin ? "Unknown user name or empty password." : "Wrong password or inactive employee."); break;
        }
        return res;
    }

    private async Task<LoginResult> LoginCoreAsync(string userName, string password, string? ip, CancellationToken ct)
    {
        var user = string.IsNullOrWhiteSpace(userName) ? null : await _users.FindByNameAsync(LegacyPassword.HtmlEncode(LegacyPassword.CheckScript(userName)));   // legacy: ValidateUser(HtmlEncode(checkScript(user)), ...)
        if (user is null || string.IsNullOrEmpty(password)) return new LoginResult(LoginStatus.InvalidCredentials, BadLogin);

        // Membership.ValidateUser: password correct AND approved AND not locked
        var passwordOk = await _users.CheckPasswordAsync(user, password);       // legacy credentials are converted here on success
        if (!passwordOk || !user.IsApproved || LockoutPolicy.IsLocked(user))
        {
            // LoginError handler: the status messages come before the wrong-password handling and do not depend on the password (legacy)
            if (!user.IsApproved) return new LoginResult(LoginStatus.NotApproved, NotApprovedMessage);
            if (LockoutPolicy.IsLocked(user)) return new LoginResult(LoginStatus.Locked, LockedMessage);
            return await WrongPasswordAsync(user, ip, ct);
        }

        // the employee must exist in the company database with JobStatus "Active"
        var resolved = await ResolveEmployeeAsync(user, contact: false, ct);
        if (resolved is null || resolved.Value.Employee is null || resolved.Value.Employee.JobStatus != "Active")
            return await WrongPasswordAsync(user, ip, ct);   // legacy quirk kept: this also lands in the wrong-password handler and counts as an attempt

        // password expiry: > 90 days -> no login, no OTP; a reset request is created and the user must set a new password
        var days = (int)(LocalNow - (user.LastPasswordChangedDate ?? DateTime.MinValue)).TotalDays;
        if (days > _policy.PasswordExpiryInDays)
        {
            var requestId = Guid.NewGuid();
            await _sql.SaveResetRequestAsync(null, _policy.ApplicationName, user.UserName!, requestId, false, ct);
            return new LoginResult(LoginStatus.PasswordExpired, ExpiredMessage, ResetRequestId: requestId);
        }

        // credentials valid and current: reset the lock counter, LastLoginDate; the OTP step follows
        LockoutPolicy.RegisterSuccess(user, LocalNow);
        await _users.UpdateAsync(user);

        // emergency switch Otp:Enabled = false: no code, the tokens at once (the same tokens the OTP step would give)
        if (!_otpOptions.Enabled)
        {
            _log.LogWarning("OTP is switched off (Otp:Enabled=false): member {User} logged in without a code.", user.UserName);
            var pair = await _tokens.IssueAsync(user, ip, ct);
            return new LoginResult(LoginStatus.Authenticated, "Login successful.", Tokens: await ToResultAsync(pair, user));
        }

        var challenge = await _otp.CreateChallengeAsync(user.Id, OtpService.Login, ct);
        var channels = new[]
        {
            new ChannelInfo("Email", !string.IsNullOrEmpty(user.Email), string.IsNullOrEmpty(user.Email) ? null : MaskEmail(user.Email)),
            new ChannelInfo("Mobile", !string.IsNullOrEmpty(resolved.Value.Employee.Mobile), string.IsNullOrEmpty(resolved.Value.Employee.Mobile) ? null : MaskMobile(resolved.Value.Employee.Mobile))
        };
        return new LoginResult(LoginStatus.OtpRequired, "A verification code is required.", challenge, channels);
    }

    private async Task<LoginResult> WrongPasswordAsync(AppUser user, string? ip, CancellationToken ct)
    {
        var wasLocked = LockoutPolicy.IsLocked(user);
        LockoutPolicy.RegisterFailure(user, LocalNow, _policy.MaxInvalidPasswordAttempts, _policy.PasswordAttemptWindowMinutes);
        await _users.UpdateAsync(user);
        if (!wasLocked && LockoutPolicy.IsLocked(user))
            Audit("AccountLocked", ActivityOutcome.Denied, user.UserName, user.CompanyId, $"Locked after {_policy.MaxInvalidPasswordAttempts} wrong passwords.", ActivityCategory.Security);
        await _sql.LogInvalidCredentialAsync(_policy.ApplicationName, user.UserName!, ip, ct);    // the typed password is not logged
        return new LoginResult(LoginStatus.InvalidCredentials, BadPassword);
    }

    // ---- OTP of the login ---------------------------------------------------------------------------------------------------------------
    public async Task<OpResult> SendLoginOtpAsync(Guid challengeId, string channel, CancellationToken ct = default)
    {
        var res = await SendLoginOtpCoreAsync(challengeId, channel, ct);
        var user = await ChallengeUserAsync(challengeId, ct);
        Audit("OtpSend", res.Ok ? ActivityOutcome.Success : ActivityOutcome.Failure, user?.UserName, user?.CompanyId, $"Sign-in code by {channel}" + (res.Ok ? "." : ": " + res.Error));
        return res;
    }

    private async Task<OpResult> SendLoginOtpCoreAsync(Guid challengeId, string channel, CancellationToken ct)
    {
        var ch = await _otp.GetActiveAsync(challengeId, OtpService.Login, ct);
        if (ch is null) return new OpResult(false, OtpService.ExpiredMessage);
        var user = await _users.FindByIdAsync(ch.UserId?.ToString() ?? "");
        if (user is null) return new OpResult(false, OtpService.ExpiredMessage);

        string? destination;
        if (string.Equals(channel, "Email", StringComparison.OrdinalIgnoreCase)) destination = user.Email;       // Membership e-mail
        else if (string.Equals(channel, "Mobile", StringComparison.OrdinalIgnoreCase))
            destination = (await ResolveEmployeeAsync(user, contact: false, ct))?.Employee?.Mobile;               // the employee's mobile (company database)
        else return new OpResult(false, "Unknown channel.");

        var isEmail = string.Equals(channel, "Email", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(destination)) return new OpResult(false, isEmail ? NoEmail : NoMobile);
        return await SendCodeAsync(challengeId, isEmail ? "Email" : "Mobile", destination, ct);
    }

    private async Task<OpResult> SendCodeAsync(Guid challengeId, string channel, string destination, CancellationToken ct)
    {
        var (code, sendError) = await _otp.PrepareCodeAsync(challengeId, channel, ct);
        if (code is null) return new OpResult(false, sendError);
        try
        {
            if (channel == "Email") await _sender.SendEmailAsync(destination, "BCS :: Account Verification Code", $"Your account verification code: {code}", ct);
            else await _sender.SendSmsAsync(destination, $"Your verification code: {code}", ct);
            return new OpResult(true);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Sending the verification code failed ({Channel}).", channel);
            return new OpResult(false, SendFailed);
        }
    }

    public async Task<(OpResult Result, TokenResult? Tokens)> VerifyLoginOtpAsync(Guid challengeId, string code, string? ip, CancellationToken ct = default)
    {
        var (res, userId) = await _otp.VerifyAsync(challengeId, OtpService.Login, code, ct);
        if (!res.Ok)
        {
            var who = await ChallengeUserAsync(challengeId, ct);
            Audit("OtpVerify", ActivityOutcome.Failure, who?.UserName, who?.CompanyId, "Sign-in code: " + res.Error);
            return (res, null);
        }
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsApproved || LockoutPolicy.IsLocked(user))
        {
            Audit("Login", ActivityOutcome.Denied, user?.UserName, user?.CompanyId, "Right code, but the account is missing, not approved or locked.");
            return (new OpResult(false, OtpService.ExpiredMessage), null);
        }
        var pair = await _tokens.IssueAsync(user, ip, ct);
        Audit("Login", ActivityOutcome.Success, user.UserName, user.CompanyId, "Signed in with the verification code.");
        return (new OpResult(true), await ToResultAsync(pair, user));
    }

    // ---- tokens ---------------------------------------------------------------------------------------------------------------------------------
    public async Task<TokenResult?> RefreshAsync(string refreshToken, string? ip, CancellationToken ct = default)
    {
        var (pair, user) = await _tokens.RefreshAsync(refreshToken, ip, ct);
        return pair is null || user is null ? null : await ToResultAsync(pair, user);
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken ct = default)
    {
        if (await _tokens.RevokeAsync(refreshToken, ct) is { } who) Audit("Logout", ActivityOutcome.Success, who.UserName, who.CompanyCode, "Signed out.");
    }

    /// <summary>"Sign out of all devices" (new, the legacy had none): ends every sign-in of the member (every browser, tab and device). An access token already given still works until it ends (AccessTokenMinutes).</summary>
    public async Task LogoutAllAsync(Guid userId, string? userName, string? companyCode, CancellationToken ct = default)
    {
        await _tokens.RevokeAllAsync(userId, ct);
        Audit("LogoutAll", ActivityOutcome.Success, userName, companyCode, "Signed out of all devices.");
    }

    public async Task<AuthUserInfo?> MeAsync(Guid userId)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        return user is null ? null : await InfoAsync(user);
    }

    // ---- change password (logged in) -----------------------------------------------------------------------------------------------------
    public async Task<OpResult> ChangePasswordAsync(Guid userId, string current, string newPassword, string confirm, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null) return new OpResult(false, SessionInvalid);
        var res = await _passwords.ChangeAsync(user, current, newPassword, confirm, ct);
        Audit("PasswordChange", res.Ok ? ActivityOutcome.Success : ActivityOutcome.Failure, user.UserName, user.CompanyId, res.Ok ? "Password changed." : res.Error);
        return res;
    }

    // ---- forgot password (ResetPassword.aspx wizard) ---------------------------------------------------------------------------------------
    /// <summary>Step 1: user name or e-mail. The user needs UserDetails and an employee record; lock and approval are NOT checked (legacy).</summary>
    public async Task<ForgotStartResult> ForgotStartAsync(string userNameOrEmail, CancellationToken ct = default)
    {
        var input = LegacyPassword.CheckScript(LegacyPassword.HtmlEncode((userNameOrEmail ?? "").Trim()));       // legacy ResetPassword.aspx: HtmlEncode, then the script-tag regex (a name with & < > " ' is stored encoded)
        if (input.Length == 0) return new ForgotStartResult(new OpResult(false, EmptyUserOrEmail));

        AppUser? user;
        var isEmail = false;
        try { isEmail = EmailRule.IsMatch(input); } catch (RegexMatchTimeoutException) { }
        if (isEmail)
        {
            var norm = _users.NormalizeEmail(input);
            var found = await _ctx.Users.Where(u => u.NormalizedEmail == norm).Take(2).ToListAsync(ct);
            user = found.Count == 1 ? found[0] : null;          // two accounts with the same e-mail: ambiguous, treated as not found
        }
        else user = await _users.FindByNameAsync(input);
        if (user is null)
        {
            Audit("ForgotPasswordStart", ActivityOutcome.Failure, isEmail ? ActivityLog.MaskEmail(input) : input, null, "No account with this user name or e-mail.");
            return new ForgotStartResult(new OpResult(false, InvalidUserOrEmail));
        }

        var resolved = await ResolveEmployeeAsync(user, contact: true, ct);
        if (resolved is null || resolved.Value.Employee is null)
        {
            Audit("ForgotPasswordStart", ActivityOutcome.Failure, user.UserName, user.CompanyId, "The account has no employee record.");
            return new ForgotStartResult(new OpResult(false, InvalidUserOrEmail));
        }
        Audit("ForgotPasswordStart", ActivityOutcome.Success, user.UserName, user.CompanyId, "Forgot password started.");

        var challenge = await _otp.CreateChallengeAsync(user.Id, OtpService.Forgot, ct);
        var emp = resolved.Value.Employee;
        var channels = new[]
        {
            new ChannelInfo("Email", !string.IsNullOrEmpty(emp.Email), string.IsNullOrEmpty(emp.Email) ? null : MaskEmail(emp.Email)),
            new ChannelInfo("Mobile", !string.IsNullOrEmpty(emp.Mobile), string.IsNullOrEmpty(emp.Mobile) ? null : MaskMobile(emp.Mobile))
        };
        return new ForgotStartResult(new OpResult(true), challenge, channels);
    }

    /// <summary>Step 2: the code goes to the e-mail / mobile of the EMPLOYEE record (server side, never an address sent by the client).</summary>
    public async Task<OpResult> ForgotSendAsync(Guid challengeId, string channel, CancellationToken ct = default)
    {
        var res = await ForgotSendCoreAsync(challengeId, channel, ct);
        var user = await ChallengeUserAsync(challengeId, ct);
        Audit("OtpSend", res.Ok ? ActivityOutcome.Success : ActivityOutcome.Failure, user?.UserName, user?.CompanyId, $"Forgot-password code by {channel}" + (res.Ok ? "." : ": " + res.Error));
        return res;
    }

    private async Task<OpResult> ForgotSendCoreAsync(Guid challengeId, string channel, CancellationToken ct)
    {
        var ch = await _otp.GetActiveAsync(challengeId, OtpService.Forgot, ct);
        if (ch is null) return new OpResult(false, OtpService.ExpiredMessage);
        var user = await _users.FindByIdAsync(ch.UserId?.ToString() ?? "");
        var emp = user is null ? null : (await ResolveEmployeeAsync(user, contact: true, ct))?.Employee;
        if (emp is null) return new OpResult(false, OtpService.ExpiredMessage);

        var isEmail = string.Equals(channel, "Email", StringComparison.OrdinalIgnoreCase);
        if (!isEmail && !string.Equals(channel, "Mobile", StringComparison.OrdinalIgnoreCase)) return new OpResult(false, "Unknown channel.");
        var destination = isEmail ? emp.Email : emp.Mobile;
        if (string.IsNullOrEmpty(destination)) return new OpResult(false, isEmail ? NoEmail : NoMobile);
        return await SendCodeAsync(challengeId, isEmail ? "Email" : "Mobile", destination, ct);
    }

    /// <summary>Step 3: right code -> a password reset request (valid 30 minutes, once) whose id the client uses on the reset page.</summary>
    public async Task<(OpResult Result, Guid? ResetRequestId)> ForgotVerifyAsync(Guid challengeId, string code, CancellationToken ct = default)
    {
        var (res, userId) = await _otp.VerifyAsync(challengeId, OtpService.Forgot, code, ct);
        if (!res.Ok)
        {
            var who = await ChallengeUserAsync(challengeId, ct);
            Audit("OtpVerify", ActivityOutcome.Failure, who?.UserName, who?.CompanyId, "Forgot-password code: " + res.Error);
            return (res, null);
        }
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null) return (new OpResult(false, OtpService.ExpiredMessage), null);
        var requestId = Guid.NewGuid();
        await _sql.SaveResetRequestAsync(null, _policy.ApplicationName, user.UserName!, requestId, false, ct);
        Audit("OtpVerify", ActivityOutcome.Success, user.UserName, user.CompanyId, "Forgot-password code correct; the user may set a new password.");
        return (new OpResult(true), requestId);
    }

    /// <summary>Account/ResetPassword.aspx: the request must exist, be unused and at most 30 minutes old; then the password rules; then the request is used up.</summary>
    public async Task<OpResult> ResetPasswordAsync(Guid resetRequestId, string newPassword, string confirm, CancellationToken ct = default)
    {
        var req = await _sql.GetResetRequestAsync(resetRequestId, ct);
        if (req is null) return new OpResult(false, TokenInvalid);
        if (req.IsUsed) return new OpResult(false, TokenAlreadyUsed);
        if (req.MinuteDiff > _policy.ResetRequestValidMinutes) return new OpResult(false, TokenExpired);

        var user = await _users.FindByIdAsync(req.UserId.ToString());
        if (user is null) return new OpResult(false, SessionInvalid);

        await using var tx = await _ctx.Database.BeginTransactionAsync(ct);          // password change + "request used" are one unit (legacy: TransactionScope)
        var res = await _passwords.ResetAsync(user, newPassword, confirm, ct);
        if (!res.Ok)
        {
            Audit("PasswordReset", ActivityOutcome.Failure, user.UserName, user.CompanyId, res.Error);
            return res;
        }
        await _sql.SaveResetRequestAsync(req.Id, _policy.ApplicationName, user.UserName!, req.SessionId, true, ct);
        await tx.CommitAsync(ct);
        Audit("PasswordReset", ActivityOutcome.Success, user.UserName, user.CompanyId, "New password set (forgot password or expired password).");
        return new OpResult(true);
    }
}
