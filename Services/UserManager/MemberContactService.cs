using System.Net;
using BCSHRS.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BCSHRS.Services.UserManager;

public record ContactResult(bool Ok, int Status, string Message);

/// <summary>
/// Step 10: Member/contact.aspx "Contact Us" (the member dashboard). Legacy: the page posts the member's comment to the WebMethod <c>EmployeeCommentPost</c>, which e-mails it (System.Web.Mail, an SMTP relay
/// without a password) to <b>hrpack@omeralpg.com</b> - the HR Pack support mailbox - with the fixed subject "Mail from {EmployeeId} of {CompanyCode}", <c>From</c> = the member's own e-mail address, an HTML body,
/// and answers the text "Your comment has been successfuly sent." or the exception text. (Older versions, now commented out, sent it to bcshrs@bcs-bd.com with copies to mainuddin@ and monzur@bcs-bd.com.)
/// </summary>
public class MemberContactService
{
    /// <summary>The mailbox of the legacy page (configurable: <c>Contact:To</c>; several addresses with ";").</summary>
    public const string LegacyMailbox = "hrpack@omeralpg.com";
    /// <summary>The page's own limit (the text box has maxlength 140 and a "N characters left" counter).</summary>
    public const int MaxLength = 140;
    private const int MaxMailsPerWindow = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly IdpDbContext _db;
    private readonly IMessageSender _sender;
    private readonly IConfiguration _config;
    private readonly IMemoryCache _cache;
    private readonly ILogger<MemberContactService> _log;
    public MemberContactService(IdpDbContext db, IMessageSender sender, IConfiguration config, IMemoryCache cache, ILogger<MemberContactService> log)
    { _db = db; _sender = sender; _config = config; _cache = cache; _log = log; }

    /// <summary>The subject of the legacy mail.</summary>
    public static string SubjectOf(string employeeId, string companyCode) => $"Mail from {employeeId} of {companyCode}";

    /// <summary>
    /// The HTML body. The legacy sent the text as HTML after a clumsy clean-up (quotes doubled, "--" removed, SQL words broken with a non-breaking space, a script-tag strip whose options were wrong); here the text
    /// is HTML-encoded (line breaks kept), so what the member typed is what HR reads and nothing in it can act as markup. The member's address is written into the mail (it is also the Reply-To).
    /// </summary>
    public static string HtmlBody(string email, string comment) =>
        "<p><strong>From:</strong> " + WebUtility.HtmlEncode(email) + "</p><p>" + WebUtility.HtmlEncode(comment).Replace("\r\n", "\n").Replace("\n", "<br />") + "</p>";

    public static string PlainBody(string email, string comment) => $"From: {email}\n\n{comment}";

    /// <summary>
    /// EmployeeCommentPost. An empty comment sends nothing (the legacy answered "" and its script still showed "Success"; here 400 "Write a message."). The legacy checked the text in the browser only; the server now
    /// refuses a script (the page's own alert text) and a text over 140 characters. New: at most 5 mails per member in 10 minutes (the legacy page could flood the HR mailbox). A failed send answers the exception text
    /// (the legacy script showed "Success" even then).
    /// </summary>
    public async Task<ContactResult> SendAsync(Guid userId, string employeeId, string companyCode, string? comment, CancellationToken ct)
    {
        comment ??= "";
        if (comment.Trim().Length == 0) return new(false, 400, "Write a message.");
        if (ComponentGroupInput.HasScript(comment)) return new(false, 400, "Great, you entered script.");
        if (comment.Length > MaxLength) return new(false, 400, $"The message can have {MaxLength} characters at most.");

        var key = $"contact:{userId:N}";
        var sent = _cache.TryGetValue(key, out int n) ? n : 0;
        if (sent >= MaxMailsPerWindow) return new(false, 429, "Too many messages. Please try again in a few minutes.");

        var email = (await _db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(ct)) ?? "";
        var to = _config["Contact:To"] is { Length: > 0 } configured ? configured : LegacyMailbox;
        try
        {
            await _sender.SendHtmlEmailAsync(to, SubjectOf(employeeId, companyCode), HtmlBody(email, comment), PlainBody(email, comment), email.Length > 0 ? email : null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "The Contact Us mail of employee {EmployeeId} ({Company}) could not be sent.", employeeId, companyCode);
            return new(false, 400, ex.Message);
        }
        _cache.Set(key, sent + 1, Window);
        return new(true, 200, "Your comment has been successfuly sent.");
    }
}
