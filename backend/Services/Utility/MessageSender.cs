using MailKit;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BCSHRS.Options;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace BCSHRS.Services.Utility;

/// <summary>Sends the e-mail / SMS of the one-time codes.</summary>
public interface IMessageSender
{
    Task SendEmailAsync(string to, string subject, string body, CancellationToken ct = default);
    /// <summary>
    /// An HTML e-mail (the legacy verification mail is an HTML template). <paramref name="plainText"/> is the same message as plain text: it is sent as the
    /// alternative part (multipart/alternative) so a client or a screen reader that does not show HTML still gets a readable mail (WCAG 1.1.1 / 1.3.1).
    /// Senders without HTML support send the text (or, without it, the HTML) as it is.
    /// </summary>
    Task SendHtmlEmailAsync(string to, string subject, string html, string? plainText = null, CancellationToken ct = default) => SendEmailAsync(to, subject, plainText ?? html, ct);
    /// <summary>An HTML e-mail whose Reply-To is <paramref name="replyTo"/> (the member's address on the Contact Us mail). A sender without reply-to support sends it without.</summary>
    Task SendHtmlEmailAsync(string to, string subject, string html, string? plainText, string? replyTo, CancellationToken ct = default) => SendHtmlEmailAsync(to, subject, html, plainText, ct);
    Task SendSmsAsync(string to, string text, CancellationToken ct = default);
}

/// <summary>Development only (Otp:UseLogSender = true): writes the message to the log instead of sending it.</summary>
public class LogMessageSender : IMessageSender
{
    private static readonly Regex UrlPattern = new(@"https?://\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly ILogger<LogMessageSender> _log;
    public LogMessageSender(ILogger<LogMessageSender> log) => _log = log;

    public Task SendEmailAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        _log.LogWarning("[DEV e-mail] to={To} subject={Subject} body={Body}", to, subject, UrlPattern.Replace(body, "[link redacted]"));
        return Task.CompletedTask;
    }

    public Task SendHtmlEmailAsync(string to, string subject, string html, string? plainText, string? replyTo, CancellationToken ct = default)
    { _log.LogWarning("[DEV e-mail] to={To} reply-to={ReplyTo} subject={Subject}", to, replyTo, subject); return Task.CompletedTask; }

    public Task SendSmsAsync(string to, string text, CancellationToken ct = default)
    { _log.LogWarning("[DEV sms] to={To} text={Text}", to, text); return Task.CompletedTask; }
}

/// <summary>
/// The real providers, configured from Sms:* and Email:* (user-secrets / environment, never from the source):
///  * e-mail: SMTP with TLS (legacy EmailSender, SmtpClient with EnableSsl). The certificate is validated (the legacy code accepted every certificate).
///  * SMS: MobiReach HTTP API as in legacy RecoverPasswordManager.SendSMS: POST auth/tokens {username,password} -> token, then
///    POST sms/send {sender, receiver[], content, msgType "T", requestType "S", contentType 1} with the bearer token; success when status = SUCCESS.
/// </summary>
public class RealMessageSender : IMessageSender
{
    private readonly EmailOptions _email;
    private readonly SmsOptions _sms;
    private readonly IHttpClientFactory _http;

    public RealMessageSender(IOptions<EmailOptions> email, IOptions<SmsOptions> sms, IHttpClientFactory http)
    { _email = email.Value; _sms = sms.Value; _http = http; }

    public Task SendEmailAsync(string to, string subject, string body, CancellationToken ct = default) => SendMailAsync(to, subject, body, null, null, ct);

    public Task SendHtmlEmailAsync(string to, string subject, string html, string? plainText = null, CancellationToken ct = default) => SendMailAsync(to, subject, plainText, html, null, ct);

    public Task SendHtmlEmailAsync(string to, string subject, string html, string? plainText, string? replyTo, CancellationToken ct = default) => SendMailAsync(to, subject, plainText, html, replyTo, ct);

    /// <summary>The mail body: plain only, or html + plain as multipart/alternative (plain first, html last, as the standard asks), or html only.</summary>
    public static MimeEntity BuildBody(string? plain, string? html)
    {
        if (html is null) return new TextPart("plain") { Text = plain ?? "" };
        if (plain is null) return new TextPart("html") { Text = html };
        var alternative = new MultipartAlternative { new TextPart("plain") { Text = plain }, new TextPart("html") { Text = html } };
        return alternative;
    }

    private async Task SendMailAsync(string to, string subject, string? plain, string? html, string? replyTo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_email.Host) || string.IsNullOrWhiteSpace(_email.From))
            throw new InvalidOperationException("E-mail is not configured (Email:Host / Email:From).");

        var msg = new MimeMessage();
        msg.From.Add(MailboxAddress.Parse(_email.From));
        // the legacy mail went to every address of "a;b;c" (an empty one makes the whole send fail, as System.Net.Mail did)
        foreach (var address in to.Split(';')) msg.To.Add(MailboxAddress.Parse(address));
        if (!string.IsNullOrWhiteSpace(replyTo)) msg.ReplyTo.Add(MailboxAddress.Parse(replyTo));
        msg.Subject = subject;
        msg.Body = BuildBody(plain, html);

        using var smtp = new SmtpClient();
        await smtp.ConnectAsync(_email.Host, _email.Port, _email.UseSsl ? SecureSocketOptions.Auto : SecureSocketOptions.None, ct);
        if (!string.IsNullOrEmpty(_email.Username)) await smtp.AuthenticateAsync(_email.Username, _email.Password, ct);
        await smtp.SendAsync(new SendRequest(msg), ct);
        await smtp.DisconnectAsync(true, ct);
    }

    public async Task SendSmsAsync(string to, string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_sms.Username) || string.IsNullOrWhiteSpace(_sms.Password))
            throw new InvalidOperationException("SMS is not configured (Sms:Username / Sms:Password).");

        var http = _http.CreateClient("sms");
        var baseUrl = _sms.BaseUrl.TrimEnd('/');

        using var tokenResp = await http.PostAsJsonAsync($"{baseUrl}/auth/tokens", new { username = _sms.Username, password = _sms.Password }, ct);
        tokenResp.EnsureSuccessStatusCode();
        var token = (await tokenResp.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct)).GetProperty("token").GetString()
                    ?? throw new InvalidOperationException("The SMS gateway returned no token.");

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/sms/send")
        {
            Content = JsonContent.Create(new { sender = _sms.Sender, receiver = new[] { to }, content = text, msgType = "T", requestType = "S", contentType = 1 })
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await http.SendAsync(req, ct);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        var ok = resp.IsSuccessStatusCode && json.TryGetProperty("status", out var st) && string.Equals(st.GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase);
        if (!ok) throw new InvalidOperationException("The SMS gateway did not accept the message.");
    }
}
