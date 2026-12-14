using System.Diagnostics;
using BCSHRS.Data;
using BCSHRS.Services.SMSManager;

namespace BCSHRS.Services.AuditLogManager;

/// <summary>
/// Audit logging L8: every e-mail and SMS the API sends (OTP codes, verification, Help / Contact mails, instant messages) is one Message row: Success or Failure, the recipient MASKED, the subject of an
/// e-mail, the time in ms and, for a failure, the kind of error. The text of the message (codes, comments) is never written. The sender itself is not changed: these wrap it, and an error is still thrown
/// to the caller exactly as before.
/// </summary>
public static class MessageAudit
{
    internal static async Task RunAsync(IActivityLog? log, string action, string targetType, string recipient, string? subject, Func<Task> send)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            await send();
            Write(log, action, ActivityOutcome.Success, targetType, recipient, subject, watch.ElapsedMilliseconds, null);
        }
        catch (Exception ex)
        {
            Write(log, action, ActivityOutcome.Failure, targetType, recipient, subject, watch.ElapsedMilliseconds, ex);
            throw;
        }
    }

    private static void Write(IActivityLog? log, string action, string outcome, string targetType, string recipient, string? subject, long ms, Exception? ex)
    {
        if (log is null) return;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(subject)) parts.Add("subject=" + Cut(subject, 120));
        parts.Add($"ms={ms}");
        if (ex is not null) parts.Add($"error={ex.GetType().Name}: {Cut(ex.Message, 200)}");
        log.Write(new ActivityEvent(ActivityCategory.Message, action, outcome, TargetType: targetType, TargetId: Mask(targetType, recipient), Details: string.Join("; ", parts)));
    }

    /// <summary>E-mail addresses (one or "a;b;c") masked one by one; a phone number masked.</summary>
    public static string Mask(string targetType, string recipient) => targetType == "Email"
        ? string.Join(";", recipient.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(ActivityLog.MaskEmail))
        : ActivityLog.MaskPhone(recipient);

    private static string Cut(string s, int max) { s = s.ReplaceLineEndings(" ").Replace(';', ','); return s.Length > max ? s[..max] + "…" : s; }
}

/// <summary>Wraps the OTP / mail / SMS sender (<see cref="IMessageSender"/>): rows EmailSend / SmsSend.</summary>
public sealed class AuditingMessageSender(IMessageSender inner, IActivityLog? log) : IMessageSender
{
    public IMessageSender Inner => inner;

    public Task SendEmailAsync(string to, string subject, string body, CancellationToken ct = default) =>
        MessageAudit.RunAsync(log, "EmailSend", "Email", to, subject, () => inner.SendEmailAsync(to, subject, body, ct));

    public Task SendHtmlEmailAsync(string to, string subject, string html, string? plainText = null, CancellationToken ct = default) =>
        MessageAudit.RunAsync(log, "EmailSend", "Email", to, subject, () => inner.SendHtmlEmailAsync(to, subject, html, plainText, ct));

    public Task SendHtmlEmailAsync(string to, string subject, string html, string? plainText, string? replyTo, CancellationToken ct = default) =>
        MessageAudit.RunAsync(log, "EmailSend", "Email", to, subject, () => inner.SendHtmlEmailAsync(to, subject, html, plainText, replyTo, ct));

    public Task SendSmsAsync(string to, string text, CancellationToken ct = default) =>
        MessageAudit.RunAsync(log, "SmsSend", "Mobile", to, null, () => inner.SendSmsAsync(to, text, ct));
}

/// <summary>Wraps the Robi gateway of the Instant Message page (<see cref="IRobiSmsSender"/>): one InstantSms row per number.</summary>
public sealed class AuditingRobiSmsSender(IRobiSmsSender inner, IActivityLog? log) : IRobiSmsSender
{
    public Task SendAsync(string to, string message, CancellationToken ct = default) =>
        MessageAudit.RunAsync(log, "InstantSms", "Mobile", to, null, () => inner.SendAsync(to, message, ct));
}
