using System.Net;
using System.Text.RegularExpressions;
using BCSHRS.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BCSHRS.Services.UserManager;

public record QuickContactResult(bool Ok, int Status, string Message);

/// <summary>
/// Step 10.2: QuickContact.aspx - the public "Help" page of the web site (a person who cannot get in describes the problem). Legacy <c>ContactButton_Click</c>: the three texts are
/// <c>HtmlEncode(checkScript(..))</c>; an e-mail address is turned into its user name; the user must exist and have employee details; the captcha must be right; then
///   1. every user that holds a role in the employee's company (<c>RoleManager.GetAllUserRoles(company)</c>, one mail per role row) whose desktop account has an e-mail and the flag <c>sent_mail</c> gets the
///      query mail (subject "BCS :: Query from BCSHRS", body "Emp Code / Emp Name / Designation / Company / Comment"),
///   2. the request is saved (SP User_InsertUpdateUserComment -> UserRemarks: employee, name, the account's e-mail, the phone number, the comment),
///   3. an SMS "Thanks.Our support team will contact very soon." goes to the phone number (a gateway whose credentials were written in the page; here the configured SMS account),
///   4. the page redirects to QuickContactSuccess.aspx: "Thanks for query.Our support team will contact you soon.".
/// </summary>
public class QuickContactService
{
    public const string Success = "Thanks for query.Our support team will contact you soon.";
    public const string SmsText = "Thanks.Our support team will contact very soon.";
    public const string Subject = "BCS :: Query from BCSHRS";
    public const int MaxUserNameLength = 120;
    public const int MaxCommentLength = 250;

    private static readonly Regex CommentPattern = new(@"^[a-zA-Z0-9_ .]*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex PhonePattern = new(@"^\d{11}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex EmailPattern = new(@"^([\w\-\.]+)@((\[[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.)|(([\w\-]+\.)+))([a-zA-Z]{2,4}|[0-9]{1,3})(\]?)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex TagPattern = new(@"</?(?i:script|embed|object|frameset|frame|iframe|meta|link|style)(.|\n|\s)*?>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly IdpDbContext _db;
    private readonly LegacySql _sql;
    private readonly IDesktopDirectory _desktop;
    private readonly IMessageSender _sender;
    private readonly MathCaptchaService _captcha;
    private readonly IConfiguration _config;
    private readonly IMemoryCache _cache;
    private readonly ILogger<QuickContactService> _log;
    public QuickContactService(IdpDbContext db, LegacySql sql, IDesktopDirectory desktop, IMessageSender sender, MathCaptchaService captcha, IConfiguration config, IMemoryCache cache, ILogger<QuickContactService> log)
    { _db = db; _sql = sql; _desktop = desktop; _sender = sender; _captcha = captcha; _config = config; _cache = cache; _log = log; }

    /// <summary>The page's validators (RequiredFieldValidator / RegularExpressionValidator, with their texts), then the text boxes' own maxlength. null = fine.</summary>
    public static string? Validate(string? userName, string? phone, string? comment)
    {
        if (string.IsNullOrWhiteSpace(userName)) return "Please enter user name or email!";
        if (userName.Length > MaxUserNameLength) return $"User name or email can have {MaxUserNameLength} characters at most.";
        if (!string.IsNullOrEmpty(phone) && !Safe(PhonePattern, phone)) return "Mobile number should be 11 digits.";
        if (!Safe(CommentPattern, comment ?? "")) return "Comment is not valid.";
        if ((comment ?? "").Length > MaxCommentLength) return $"Comment can have {MaxCommentLength} characters at most.";
        return null;
    }

    private static bool Safe(Regex r, string text)
    {
        try { return r.IsMatch(text); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    /// <summary>checkScript: removes script, embed, object, frameset, frame, iframe, meta, link and style tags.</summary>
    public static string CheckScript(string input)
    {
        try { return TagPattern.Replace(input, ""); }
        catch (RegexMatchTimeoutException) { return ""; }
    }

    /// <summary>HttpUtility.HtmlEncode(checkScript(text)): what the legacy page worked with and stored.</summary>
    public static string Clean(string? input) => WebUtility.HtmlEncode(CheckScript(input ?? ""));

    /// <summary>The body of the query mail: the legacy five lines (the odd space before "Designation" is the legacy's) and, as asked, the e-mail address the employee registered with ("Emp Mail").</summary>
    public static string MailBody(string employeeId, string employeeName, string employeeMail, string designation, string company, string comment) =>
        "Emp Code: " + employeeId + "\nEmp Name: " + employeeName + "\nEmp Mail: " + employeeMail + "\n Designation:" + designation + "\nCompany: " + company + "\nComment: " + comment;

    private async Task<(string Name, string Designation)> EmployeeAsync(string domain, string company, string employeeId, CancellationToken ct)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) return ("", "");
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SELECT ename, desig FROM TT_EMP WHERE company_code = @company AND code = @code", conn);
        cmd.Parameters.AddWithValue("@company", company);
        cmd.Parameters.AddWithValue("@code", employeeId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.IsDBNull(0) ? "" : r.GetString(0), r.IsDBNull(1) ? "" : r.GetString(1)) : ("", "");
    }

    private bool Allow(string key, int max, TimeSpan window)
    {
        var n = _cache.TryGetValue(key, out int v) ? v : 0;
        if (n >= max) return false;
        _cache.Set(key, n + 1, window);
        return true;
    }

    public async Task<QuickContactResult> SendAsync(string? userNameOrEmail, string? phone, string? comment, Guid captchaChallengeId, string? captchaAnswer, string? ip, CancellationToken ct)
    {
        if (Validate(userNameOrEmail, phone, comment) is { } invalid) return new(false, 400, invalid);

        // new: this page is public and mails the company's admins: a limit per address and per person, and the captcha is looked at FIRST (the legacy looked at it only after the user was found, so the page
        // told anybody which names exist without a captcha)
        // per IP: RateLimit:QuickContactPerIpPerHour (default 100; was 10, too low when a whole office comes from one public IP)
        if (!Allow($"quick:ip:{ip}", _config.GetValue("RateLimit:QuickContactPerIpPerHour", 100), TimeSpan.FromHours(1)) || !Allow($"quick:user:{userNameOrEmail!.Trim().ToUpperInvariant()}", 3, TimeSpan.FromMinutes(10)))
            return new(false, 429, "Too many requests. Please try again later.");
        if (!_captcha.Verify(captchaChallengeId, captchaAnswer)) return new(false, 400, "Invalid Captcha.");

        var input = Clean(userNameOrEmail);
        var phoneText = Clean(phone);
        var commentText = Clean(comment);

        var userName = Safe(EmailPattern, input) ? (await _db.Users.AsNoTracking().Where(u => u.NormalizedEmail == input.ToUpper()).Select(u => u.UserName).FirstOrDefaultAsync(ct)) ?? "" : input;
        if (userName.Length == 0) return new(false, 400, "User Name or Email is not valid. Please provide valid Employee Credential.");     // the legacy did nothing and said nothing here
        var normalized = userName.ToUpper();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedUserName == normalized, ct);
        if (user is null) return new(false, 400, "User Name or Email is not valid. Please provide valid Employee Credential.");
        if (string.IsNullOrEmpty(user.EmployeeId) || string.IsNullOrEmpty(user.CompanyId)) return new(false, 400, "Please provide valid Employee Credential.");

        var company = await _sql.GetCompanyAsync(user.CompanyId, ct);
        var (name, designation) = company is null ? ("", "") : await EmployeeAsync(company.Value.Domain, user.CompanyId, user.EmployeeId, ct);
        var email = user.Email ?? "";

        // 1. the company's admins that want the mails (one mail per role row, as the legacy loop)
        foreach (var role in await _sql.GetCompanyUserRolesAsync(user.CompanyId, ct))
        {
            try
            {
                var admin = await _desktop.GetUserAsync(role.UserName, ct);
                if (admin is null || string.IsNullOrEmpty(admin.Email) || !admin.SentMail) continue;
                await _sender.SendEmailAsync(admin.Email, Subject, MailBody(user.EmployeeId, name, email, designation, user.CompanyId, commentText), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "The Help query mail to admin {Admin} of company {Company} could not be sent.", role.UserName, user.CompanyId); }     // the legacy ignored a failed mail
        }

        // 2. the request is saved
        try { await _sql.SaveUserCommentAsync(user.EmployeeId, user.CompanyId, name, email, phoneText, commentText, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "The Help request of {EmployeeId} could not be saved.", user.EmployeeId); return new(false, 400, "Error:" + ex.Message); }

        // 3. the thanks SMS; a failure no longer turns a request that was mailed and saved into an error (the legacy showed "Error:" and the person tried again)
        if (phoneText.Length > 0)
        {
            try { await _sender.SendSmsAsync(phoneText, SmsText, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "The Help thanks SMS could not be sent."); }
        }
        return new(true, 200, Success);
    }
}
