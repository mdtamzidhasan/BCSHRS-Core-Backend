using System.Security.Claims;
using System.Threading.Channels;
using BCSHRS.Data;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Services.AuditLogManager;

/// <summary>
/// One thing that happened, for the activity log (dbo.ActivityLog in BCSHRS_idp). User, user type, company, IP, browser and correlation id are taken from the current request when
/// they are not given (give them for a sign-in, where nobody is signed in yet). <paramref name="Details"/> is short readable text: NEVER a password, OTP code, token or salary amount;
/// mask e-mail and phone with <see cref="ActivityLog.MaskEmail"/> / <see cref="ActivityLog.MaskPhone"/>.
/// </summary>
public record ActivityEvent(string Category, string Action, string Outcome,
    string? TargetType = null, string? TargetId = null, string? Details = null,
    string? UserName = null, string? UserType = null, string? CompanyCode = null);

/// <summary>Writes the activity log. Never throws and never waits for the database: the row goes through a queue (see <see cref="ActivityLogWriter"/>).</summary>
public interface IActivityLog
{
    void Write(ActivityEvent e);
}

/// <summary>
/// Audit logging step L2. Every event is (1) written at once as a "BCSHRS.Activity" line to the technical log file (90 days, see AppLogging) and (2) queued for the database
/// (1 year). When the queue is full or the database is down the row is missing from the table but is still in the file.
/// Settings: <c>ActivityLog:Enabled</c> (true; false = file line only), <c>ActivityLog:RetainDays</c> (365), <c>ActivityLog:QueueSize</c> (10000).
/// </summary>
public sealed class ActivityLog : IActivityLog
{
    private readonly ActivityLogQueue _queue;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger _log;
    private readonly bool _enabled;

    public ActivityLog(ActivityLogQueue queue, IHttpContextAccessor http, IConfiguration config, ILoggerFactory logs)
    {
        _queue = queue;
        _http = http;
        _log = logs.CreateLogger("BCSHRS.Activity");
        _enabled = config.GetValue("ActivityLog:Enabled", true);
    }

    public void Write(ActivityEvent e)
    {
        try
        {
            var entry = Build(e, _http.HttpContext, DateTime.UtcNow);
            _log.LogInformation("Activity {Category}.{Action} {Outcome}: user {UserName} ({UserType}), company {CompanyCode}, target {TargetType} {TargetId}; {Details}",
                entry.Category, entry.Action, entry.Outcome, entry.UserName, entry.UserType, entry.CompanyCode, entry.TargetType, entry.TargetId, entry.Details);
            if (_enabled && !_queue.TryAdd(entry))
                _log.LogWarning("The activity log queue is full: {Category}.{Action} is only in this file, not in the database.", entry.Category, entry.Action);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The activity {Category}.{Action} could not be logged.", e.Category, e.Action);   // logging must never break the request
        }
    }

    /// <summary>The row of an event: what is not given comes from the request (claims "name", "userType", "companyCode"; client IP; User-Agent; correlation id). Texts are cut to the column sizes.</summary>
    public static ActivityLogEntry Build(ActivityEvent e, HttpContext? context, DateTime nowUtc)
    {
        var user = context?.User;
        string? Claim(string type) => user?.FindFirstValue(type) is { Length: > 0 } v ? v : null;
        return new ActivityLogEntry
        {
            OccurredAt = nowUtc,
            Category = Cut(e.Category, 20) ?? "",
            Action = Cut(e.Action, 80) ?? "",
            Outcome = Cut(e.Outcome, 10) ?? "",
            UserName = Cut(e.UserName ?? Claim("name") ?? user?.Identity?.Name, 256),
            UserType = Cut(e.UserType ?? Claim("userType"), 10),
            CompanyCode = Cut(e.CompanyCode ?? Claim("companyCode"), 50),
            TargetType = Cut(e.TargetType, 40),
            TargetId = Cut(e.TargetId, 100),
            Details = Cut(e.Details, 2000),
            IpAddress = Cut(context?.Connection.RemoteIpAddress?.ToString(), 45),
            UserAgent = Cut(context?.Request.Headers.UserAgent.ToString(), 300),
            CorrelationId = Cut(context?.TraceIdentifier, 32),
        };
    }

    private static string? Cut(string? s, int max) => string.IsNullOrEmpty(s) ? null : s.Length <= max ? s : s[..max];

    /// <summary>"tamzid@example.com" → "ta***@example.com" (the domain stays, to tell work and private mail apart).</summary>
    /// <summary>An HTTP status as an outcome: 2xx Success, 401 / 403 / 429 Denied, anything else Failure.</summary>
    public static string OutcomeOf(int status) => status is >= 200 and < 300 ? ActivityOutcome.Success : status is 401 or 403 or 429 ? ActivityOutcome.Denied : ActivityOutcome.Failure;

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "";
        var at = email.IndexOf('@');
        if (at <= 0) return "***";
        return email[..Math.Min(2, at)] + "***" + email[at..];
    }

    /// <summary>"01763013658" → "017*****658".</summary>
    public static string MaskPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return "";
        var p = phone.Trim();
        return p.Length <= 6 ? "***" : p[..3] + new string('*', p.Length - 6) + p[^3..];
    }
}

/// <summary>The queue between the requests and the database writer (bounded: a flood of events cannot eat the memory).</summary>
public sealed class ActivityLogQueue
{
    private readonly Channel<ActivityLogEntry> _channel;
    public ActivityLogQueue(IConfiguration config) =>
        _channel = Channel.CreateBounded<ActivityLogEntry>(new BoundedChannelOptions(Math.Max(100, config.GetValue("ActivityLog:QueueSize", 10000)))
        {
            FullMode = BoundedChannelFullMode.Wait,     // with TryWrite: a full queue answers false (the caller logs it) instead of dropping silently
            SingleReader = true,
        });
    public bool TryAdd(ActivityLogEntry e) => _channel.Writer.TryWrite(e);
    public ChannelReader<ActivityLogEntry> Reader => _channel.Reader;
}

/// <summary>
/// Background writer: saves the queued rows in batches (up to 200, at least once a second), tries a failed batch once more after 5 s, and at shutdown saves what is left.
/// Every 6 hours (first time 1 minute after start) it deletes rows older than <c>ActivityLog:RetainDays</c> (365), 5000 at a time.
/// </summary>
public sealed class ActivityLogWriter : BackgroundService
{
    private const int BatchSize = 200;
    private readonly ActivityLogQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ActivityLogWriter> _log;
    private readonly int _retainDays;
    private DateTime _nextCleanup;

    public ActivityLogWriter(ActivityLogQueue queue, IServiceScopeFactory scopes, IConfiguration config, ILogger<ActivityLogWriter> log)
    {
        _queue = queue;
        _scopes = scopes;
        _log = log;
        _retainDays = Math.Max(1, config.GetValue("ActivityLog:RetainDays", 365));
        _nextCleanup = DateTime.UtcNow.AddMinutes(1);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var batch = new List<ActivityLogEntry>(BatchSize);
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using (var tick = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    tick.CancelAfter(TimeSpan.FromSeconds(1));
                    try { if (await _queue.Reader.WaitToReadAsync(tick.Token)) Drain(batch); }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
                }
                if (batch.Count > 0) await SaveAsync(batch, retry: true, stop);
                if (DateTime.UtcNow >= _nextCleanup) await CleanupAsync(stop);
            }
        }
        catch (OperationCanceledException) { }
        // shutdown: save what is still queued (no retry, no waiting)
        Drain(batch, int.MaxValue);
        if (batch.Count > 0) await SaveAsync(batch, retry: false, CancellationToken.None);
    }

    /// <summary>After the loop has ended, saves what is still queued. Needed because a stop that comes before the loop has started (.NET 10 starts it on the thread pool) skips the loop and its own final save.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        var rest = new List<ActivityLogEntry>();
        Drain(rest, int.MaxValue);
        if (rest.Count > 0) await SaveAsync(rest, retry: false, CancellationToken.None);
    }

    private void Drain(List<ActivityLogEntry> batch, int max = BatchSize)
    {
        while (batch.Count < max && _queue.Reader.TryRead(out var e)) batch.Add(e);
    }

    /// <summary>Saves a batch and clears it. A batch that fails twice is given up (its rows are in the technical log file). <paramref name="ct"/> only cuts the 5-second wait before the retry.</summary>
    public async Task SaveAsync(List<ActivityLogEntry> batch, bool retry, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IdpDbContext>();
                db.ActivityLog.AddRange(batch);
                await db.SaveChangesAsync(CancellationToken.None);   // never cancelled: a shutdown in the middle of a save must not lose the batch
                break;
            }
            catch (Exception ex)
            {
                if (retry && attempt == 1)
                {
                    _log.LogWarning(ex, "Saving {Count} activity rows failed; trying once more in 5 seconds.", batch.Count);
                    try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { }
                    continue;
                }
                _log.LogError(ex, "{Count} activity rows could not be saved to the database (each one is in this log file as a BCSHRS.Activity line).", batch.Count);
                break;
            }
        }
        batch.Clear();
    }

    /// <summary>Deletes rows older than the retention, 5000 per statement (short locks). Returns the number deleted.</summary>
    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        _nextCleanup = DateTime.UtcNow.AddHours(6);
        var deleted = 0;
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IdpDbContext>();
            if (!db.Database.IsRelational()) return 0;
            var cutoff = DateTime.UtcNow.AddDays(-_retainDays);
            int n;
            do
            {
                n = await db.Database.ExecuteSqlInterpolatedAsync($"DELETE TOP (5000) FROM dbo.ActivityLog WHERE OccurredAt < {cutoff}", ct);
                deleted += n;
            } while (n == 5000 && !ct.IsCancellationRequested);
            if (deleted > 0) _log.LogInformation("Deleted {Count} activity rows older than {Days} days.", deleted, _retainDays);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Deleting old activity rows failed; it is tried again in 6 hours.");
        }
        return deleted;
    }
}

public static class ActivityLogExtensions
{
    /// <summary>The activity log: the writer service, its queue and the background saver. Needs IdpDbContext (AddIdpIdentity).</summary>
    public static IServiceCollection AddBcshrsActivityLog(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<ActivityLogQueue>();
        services.AddSingleton<IActivityLog, ActivityLog>();
        services.AddHostedService<ActivityLogWriter>();
        // L4: every admin POST / PUT / DELETE / PATCH under api/admin gets one DataChange row (see ActivityAuditFilter)
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o => o.Filters.Add<ActivityAuditFilter>());
        return services;
    }
}

public static class ActivityLogHttpExtensions
{
    /// <summary>Writes an activity from a controller or filter. A host without the activity log (some test hosts) simply writes nothing.</summary>
    public static void Audit(this HttpContext context, ActivityEvent e) => context.RequestServices.GetService<IActivityLog>()?.Write(e);

    public const string CountKey = "BCSHRS.ActivityCount";

    /// <summary>L7: how many employees a print / bulk report of this request covers; the DataAccess row gets <c>employees=N</c>. Null (no list) is not written.</summary>
    public static void ActivityCount(this HttpContext context, int? count)
    {
        if (count is not null) context.Items[CountKey] = count.Value;
    }
}
