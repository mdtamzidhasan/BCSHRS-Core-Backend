using System.Text.RegularExpressions;
using BCSHRS.Data;
using BCSHRS.Options;
using BCSHRS.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BCSHRS.Services.CustomMembershipProvider;

public record RegistrationResult(bool Ok, string? Error = null, bool EmailDeliveryFailed = false);
public record EmailConfirmationResult(bool Ok, string? Error = null);

public interface IRegistrationService
{
    Task<RegistrationResult> RegisterAsync(
        string userName,
        string employeeId,
        string companyCode,
        string email,
        string password,
        string confirmPassword,
        Guid captchaChallengeId,
        string captchaAnswer,
        bool acceptTerms,
        CancellationToken ct = default);

    Task<EmailConfirmationResult> ConfirmEmailAsync(Guid userId, string token, CancellationToken ct = default);
}

/// <summary>Legacy Register.aspx member registration and email-link verification, using ASP.NET Core Identity.</summary>
public class RegistrationService : IRegistrationService
{
    private static readonly Regex EmailRule = new(
        @"^([\w-\.]+)@((\[[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.)|(([\w-]+\.)+))([a-zA-Z]{2,4}|[0-9]{1,3})(\]?)$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly IdpDbContext _ctx;
    private readonly IdentityUserManager _users;
    private readonly ICompanyLookup _companies;
    private readonly IEmployeeDirectory _employees;
    private readonly MathCaptchaService _captcha;
    private readonly IMessageSender _sender;
    private readonly EmailVerificationOptions _verification;
    private readonly TimeProvider _time;
    private readonly ILogger<RegistrationService> _log;

    public RegistrationService(
        IdpDbContext ctx,
        IdentityUserManager users,
        ICompanyLookup companies,
        IEmployeeDirectory employees,
        MathCaptchaService captcha,
        IMessageSender sender,
        IOptions<EmailVerificationOptions> verification,
        TimeProvider time,
        ILogger<RegistrationService> log)
    {
        _ctx = ctx;
        _users = users;
        _companies = companies;
        _employees = employees;
        _captcha = captcha;
        _sender = sender;
        _verification = verification.Value;
        _time = time;
        _log = log;
    }

    public async Task<RegistrationResult> RegisterAsync(
        string userName,
        string employeeId,
        string companyCode,
        string email,
        string password,
        string confirmPassword,
        Guid captchaChallengeId,
        string captchaAnswer,
        bool acceptTerms,
        CancellationToken ct = default)
    {
        if (!PasswordRules.MeetsRegistrationPageRule(password))
            return new RegistrationResult(false, "Password must be 8-15 characters and contain uppercase, lowercase, digit, and special character (@#$%^+=).");
        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            return new RegistrationResult(false, "The Password and Confirmation Password must match.");

        try
        {
            if (!EmailRule.IsMatch(email))
                return new RegistrationResult(false, "Please provide a valid email address.");
        }
        catch (RegexMatchTimeoutException)
        {
            return new RegistrationResult(false, "Please provide a valid email address.");
        }

        if (!TryGetVerificationEndpoint(out var verificationEndpoint))
            return new RegistrationResult(false, "EmailVerification:PublicApiBaseUrl must be configured as an absolute HTTPS URL.", EmailDeliveryFailed: true);

        // new (OWASP-AUDIT F3, bot protection): the captcha BEFORE any database lookup. The legacy checked it last, so a script could learn without a captcha which company, employee, user name
        // and e-mail exist. The texts are the legacy ones; only the order is new.
        if (!_captcha.Verify(captchaChallengeId, captchaAnswer))
            return new RegistrationResult(false, "Invalid Captcha.");

        // legacy Register.aspx.cs: username, e-mail, company code and employee code are stored as HtmlEncode(checkScript(text))
        userName = Clean(userName); email = Clean(email); companyCode = Clean(companyCode); employeeId = Clean(employeeId);

        var company = await _companies.GetCompanyAsync(companyCode, ct);
        if (company is null)
            return InvalidEmployeeCredentials();

        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(companyCode))
            return new RegistrationResult(false, "Employee ID or Company ID should not be null");

        if (await _users.FindByNameAsync(userName) is not null)
            return new RegistrationResult(false, "User Name already exists.");

        if (!await _employees.CheckRegistrationCredentialsAsync(company.Value.Domain, companyCode, employeeId, email, ct))
            return InvalidEmployeeCredentials();

        var normalizedEmail = _users.NormalizeEmail(email);
        if (await _ctx.Users.AsNoTracking().AnyAsync(u => u.NormalizedEmail == normalizedEmail, ct))
            return new RegistrationResult(false, "That email already exists. Please select a different email id.");

        if (!acceptTerms)
            return new RegistrationResult(false, "Please accept the terms.");

        var now = _time.GetLocalNow().DateTime;
        var user = new AppUser
        {
            UserName = userName,
            Email = email,
            EmailConfirmed = false,
            IsApproved = false,
            EmployeeId = employeeId,
            CompanyId = companyCode,
            CreateDate = now,
            LastPasswordChangedDate = now
        };

        var created = await _users.CreateAsync(user, password);
        if (!created.Succeeded)
            return new RegistrationResult(false, string.Join("; ", created.Errors.Select(e => e.Description)));

        try
        {
            var token = await _users.GenerateEmailConfirmationTokenAsync(user);
            var url = QueryHelpers.AddQueryString(verificationEndpoint, new Dictionary<string, string?>
            {
                ["userId"] = user.Id.ToString(),
                ["token"] = token
            });
            await _sender.SendHtmlEmailAsync(email, "BCS :: Account Verification", VerificationMail(userName, url), VerificationMailText(userName, url), ct);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Registration verification e-mail delivery failed for user {UserId}.", user.Id);
            var failureMessage = "The verification e-mail could not be sent. Please try again later.";
            try
            {
                var deleted = await _users.DeleteAsync(user);
                if (!deleted.Succeeded)
                {
                    _log.LogCritical("Could not remove pending user {UserId} after verification e-mail delivery failed: {Errors}",
                        user.Id, string.Join("; ", deleted.Errors.Select(e => e.Description)));
                    failureMessage = "The verification e-mail failed and the pending account could not be removed. Please contact support.";
                }
            }
            catch (Exception cleanupException)
            {
                _log.LogCritical(cleanupException, "Could not remove pending user {UserId} after verification e-mail delivery failed.", user.Id);
                failureMessage = "The verification e-mail failed and the pending account could not be removed. Please contact support.";
            }

            if (ex is OperationCanceledException && ct.IsCancellationRequested)
                throw;

            return new RegistrationResult(false, failureMessage, EmailDeliveryFailed: true);
        }

        return new RegistrationResult(true);
    }

    public async Task<EmailConfirmationResult> ConfirmEmailAsync(Guid userId, string token, CancellationToken ct = default)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null)
            return new EmailConfirmationResult(false, "This verification link is not valid.");
        if (user.EmailConfirmed && user.IsApproved)
            return new EmailConfirmationResult(true);

        await using var tx = await _ctx.Database.BeginTransactionAsync(ct);
        var confirmed = await _users.ConfirmEmailAsync(user, token);
        if (!confirmed.Succeeded)
            return new EmailConfirmationResult(false, "This verification link is invalid or has expired.");

        user.IsApproved = true;
        var updated = await _users.UpdateAsync(user);
        if (!updated.Succeeded)
            throw new InvalidOperationException(string.Join("; ", updated.Errors.Select(e => e.Description)));

        await tx.CommitAsync(ct);
        return new EmailConfirmationResult(true);
    }

    private bool TryGetVerificationEndpoint(out string endpoint)
    {
        endpoint = "";
        // the legacy link (Verify.aspx?ID=...) opened a web page; here the link opens the React page /verify-email (it calls the API and shows the result). Without PublicWebBaseUrl the link is the API's own.
        if (Uri.TryCreate(_verification.PublicWebBaseUrl, UriKind.Absolute, out var webUri) &&
            (webUri.Scheme == Uri.UriSchemeHttps || (webUri.Scheme == Uri.UriSchemeHttp && webUri.IsLoopback)))
        {
            endpoint = $"{webUri.ToString().TrimEnd('/')}/verify-email";
            return true;
        }
        if (!Uri.TryCreate(_verification.PublicApiBaseUrl, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttps && !baseUri.IsLoopback))
            return false;

        endpoint = $"{baseUri.ToString().TrimEnd('/')}/api/auth/verify-email";
        return true;
    }

    private static string Clean(string text) => LegacyPassword.HtmlEncode(LegacyPassword.CheckScript(text));

    // the text of the legacy EmailTemplates/NewAccountTemplate.htm (the link is an Identity e-mail confirmation link instead of Verify.aspx?ID=<guid>)
    private static string VerificationMail(string userName, string verifyUrl)
    {
        var url = System.Net.WebUtility.HtmlEncode(verifyUrl);
        // same words as the legacy template; added for accessibility: doctype, language, page title and a single top-level heading (h1)
        return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Welcome to BCSHRS!</title></head><body style=\"font-family:Verdana;\"><h1 style=\"font-size:1.5em;\">Welcome to BCSHRS!</h1>"
            + $"<p>Hello, {userName}. You are receiving this email because you recently created a new account at BCSHRS . To complete the registration process please visit the following link:</p>"
            + $"<p><a href=\"{url}\">{url}</a></p>"
            + "<p>After visiting the above link you can log into the site!</p>"
            + "<p>If you have any problems verifying your account, please reply to this email to get assistance.</p>"
            + "<p style=\"color:#b00020;\"><b> This url contains sensetive information.Never share this url to anyone.</b></p>"     // dark red: 6.6:1 on white (plain \"red\" is 4:1)
            + "<p>Thanks!</p></body></html>";
    }

    /// <summary>The same mail as plain text (the alternative part of the message).</summary>
    internal static string VerificationMailText(string userName, string verifyUrl) =>
        "Welcome to BCSHRS!" + NewLines
        + $"Hello, {userName}. You are receiving this email because you recently created a new account at BCSHRS . To complete the registration process please visit the following link:" + NewLines
        + verifyUrl + NewLines
        + "After visiting the above link you can log into the site!" + NewLines
        + "If you have any problems verifying your account, please reply to this email to get assistance." + NewLines
        + "This url contains sensetive information.Never share this url to anyone." + NewLines
        + "Thanks!";

    /// <summary>A blank line between the paragraphs of the plain-text mail (e-mail uses CR LF).</summary>
    private const string NewLines = "\r\n\r\n";

    private static RegistrationResult InvalidEmployeeCredentials() =>
        new(false, "Employee Credentials are not valid. Please provide valid Employee Credentials.");
}
