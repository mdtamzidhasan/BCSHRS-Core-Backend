using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using BCSHRS.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace BCSHRS.Services.ReportManager;

/// <summary>Settings of the background print jobs (L9, owner decisions 2026-12-14). No rate limit: a big print waits in a queue, nobody is refused.</summary>
public class PrintJobOptions
{
    /// <summary>A scope PDF print of up to this many employees comes at once, as before; a bigger one becomes a background job.</summary>
    public int InstantMaxEmployees { get; set; } = 100;
    /// <summary>
    /// A lower limit for a slow kind (key = the job kind, e.g. "payslip"). Owner decision 2026-12-14: payslip 20, because the legacy SP proc_sal_ded takes ~1.2 s per employee
    /// without the index of sql/11 (100 payslips would pass the proxy / IIS timeouts). Raise it again when that index is on the server.
    /// </summary>
    public Dictionary<string, int> InstantMaxByKind { get; set; } = new(StringComparer.OrdinalIgnoreCase) { ["payslip"] = 20 };
    /// <summary>Where the ready files are kept (encrypted). Default: a folder in the system temp folder, outside the web site. Only the app-pool account needs access.</summary>
    public string? Folder { get; set; }
    /// <summary>A ready file is deleted this many hours after it was made.</summary>
    public int KeepHours { get; set; } = 24;
    /// <summary>All kept files together may not be bigger than this; a new job then fails with a message instead of filling the disk.</summary>
    public int MaxTotalMB { get; set; } = 5120;
}

public enum PrintJobState { Queued, Running, Building, Ready, Failed, Cancelled }

/// <summary>Who may see and download a job: the admin who started it, in the same company and domain.</summary>
public record PrintJobOwner(string UserName, string Domain, string CompanyCode, int ProfileId);

/// <summary>Makes the PDF of a job: reports progress through <c>done</c> (one call per employee) and returns the PDF bytes. Uses only the given (job's own) service scope.</summary>
public delegate Task<byte[]> PrintJobWork(IServiceProvider services, Action done, CancellationToken ct);

public sealed class PrintJob
{
    internal PrintJob(PrintJobOwner owner, string kind, int webEventId, string fileName, int total, PrintJobWork work)
    { Owner = owner; Kind = kind; WebEventId = webEventId; FileName = fileName; Total = total; Work = work; }

    public Guid Id { get; } = Guid.NewGuid();
    public PrintJobOwner Owner { get; }
    public string Kind { get; }
    /// <summary>The report event whose CanRead is checked again at download.</summary>
    public int WebEventId { get; }
    public string FileName { get; }
    public int Total { get; }
    private int _done;
    public int Done => Volatile.Read(ref _done);
    internal void Step() => Interlocked.Increment(ref _done);
    public PrintJobState State { get; internal set; } = PrintJobState.Queued;
    public string? Error { get; internal set; }
    public DateTime CreatedAt { get; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; internal set; }
    public DateTime? FinishedAt { get; internal set; }
    public long Bytes { get; internal set; }
    public int Pages { get; internal set; }
    internal string? Path { get; set; }
    internal PrintJobWork? Work { get; set; }
    internal CancellationTokenSource Cancel { get; } = new();
}

/// <summary>
/// L9: the background print jobs. A scope PDF print with more than <see cref="PrintJobOptions.InstantMaxEmployees"/> employees is queued here; ONE job runs at a time (owner decision: safest for
/// RAM / CPU), the others wait. The file is encrypted with ASP.NET Data Protection, kept outside the site, and deleted after <see cref="PrintJobOptions.KeepHours"/>. Jobs live in memory (one server):
/// after a restart they are gone (the status call answers 404 and the page asks to print again) and the left-over files are deleted at start.
/// </summary>
public sealed class PrintJobService : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, PrintJob> _jobs = new();
    private readonly Channel<PrintJob> _queue = Channel.CreateUnbounded<PrintJob>(new UnboundedChannelOptions { SingleReader = true });
    private readonly IServiceScopeFactory _scopes;
    private readonly IDataProtector _protector;
    private readonly ILogger<PrintJobService> _log;
    private readonly PrintJobOptions _options;
    private readonly IActivityLog? _activity;

    public PrintJobService(IServiceScopeFactory scopes, IDataProtectionProvider protection, IOptions<PrintJobOptions> options, ILogger<PrintJobService> log, IActivityLog? activity = null)
    {
        _scopes = scopes; _protector = protection.CreateProtector("BCSHRS.PrintJobs.v1"); _options = options.Value; _log = log; _activity = activity;
        Folder = string.IsNullOrWhiteSpace(_options.Folder) ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bcshrs-print-jobs") : _options.Folder;
    }

    public string Folder { get; }
    public int InstantMax => Math.Max(1, _options.InstantMaxEmployees);

    /// <summary>The instant limit of one kind: its own (PrintJobs:InstantMaxByKind) when set, else <see cref="InstantMax"/>.</summary>
    public int InstantMaxFor(string kind) =>
        _options.InstantMaxByKind.FirstOrDefault(k => string.Equals(k.Key, kind, StringComparison.OrdinalIgnoreCase)) is { Key: not null } own ? Math.Max(1, own.Value) : InstantMax;
    public TimeSpan Keep => TimeSpan.FromHours(Math.Max(1, _options.KeepHours));

    public PrintJob Enqueue(PrintJobOwner owner, string kind, int webEventId, string fileName, int total, PrintJobWork work)
    {
        var job = new PrintJob(owner, kind, webEventId, fileName, total, work);
        _jobs[job.Id] = job;
        _queue.Writer.TryWrite(job);
        return job;
    }

    /// <summary>The job, only for its owner (another admin gets null, the same answer as an unknown id).</summary>
    public PrintJob? Find(Guid id, PrintJobOwner who) =>
        _jobs.TryGetValue(id, out var job) && Same(job.Owner, who) ? job : null;

    public IReadOnlyList<PrintJob> Mine(PrintJobOwner who) => _jobs.Values.Where(j => Same(j.Owner, who)).OrderByDescending(j => j.CreatedAt).ToList();

    private static bool Same(PrintJobOwner a, PrintJobOwner b) =>
        string.Equals(a.UserName, b.UserName, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Domain, b.Domain, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.CompanyCode, b.CompanyCode, StringComparison.OrdinalIgnoreCase);

    /// <summary>1 = next to run, 0 = not waiting.</summary>
    public int Position(PrintJob job) => job.State != PrintJobState.Queued ? 0
        : _jobs.Values.Count(j => j.State == PrintJobState.Queued && j.CreatedAt <= job.CreatedAt) + (_jobs.Values.Any(j => j.State is PrintJobState.Running or PrintJobState.Building) ? 1 : 0);

    public DateTime? ExpiresAt(PrintJob job) => job.State == PrintJobState.Ready ? job.FinishedAt + Keep : null;

    /// <summary>The decrypted PDF of a ready job, or null.</summary>
    public async Task<byte[]?> ReadAsync(PrintJob job, CancellationToken ct)
    {
        if (job.State != PrintJobState.Ready || job.Path is null || !File.Exists(job.Path)) return null;
        return _protector.Unprotect(await File.ReadAllBytesAsync(job.Path, ct));
    }

    /// <summary>Cancels a waiting or running job, or deletes a finished one (with its file).</summary>
    public void Remove(PrintJob job)
    {
        job.Cancel.Cancel();
        if (job.State is PrintJobState.Queued) { job.State = PrintJobState.Cancelled; job.FinishedAt = DateTime.UtcNow; }
        if (job.State is PrintJobState.Ready or PrintJobState.Failed or PrintJobState.Cancelled) Forget(job);
    }

    private void Forget(PrintJob job)
    {
        _jobs.TryRemove(job.Id, out _);
        job.Work = null;
        DeleteFile(job.Path);
    }

    private void DeleteFile(string? path)
    {
        try { if (path is not null && File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { _log.LogWarning(ex, "Could not delete the print file {File}", path); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Directory.CreateDirectory(Folder);
        // files of an earlier run cannot be used any more (the jobs were in memory): delete them
        foreach (var f in Directory.EnumerateFiles(Folder, "*.pdf.bin")) DeleteFile(f);
        using var sweep = new PeriodicTimer(TimeSpan.FromMinutes(10));
        var sweeping = SweepLoopAsync(sweep, stoppingToken);
        try
        {
            await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
                if (job.State == PrintJobState.Queued) await RunAsync(job, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        await sweeping;
    }

    private async Task SweepLoopAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { while (await timer.WaitForNextTickAsync(ct)) Sweep(DateTime.UtcNow); }
        catch (OperationCanceledException) { }
    }

    /// <summary>Deletes ready files older than <see cref="Keep"/> and forgets finished jobs after that time.</summary>
    public void Sweep(DateTime nowUtc)
    {
        foreach (var job in _jobs.Values)
            if (job.FinishedAt is { } done && nowUtc - done >= Keep) Forget(job);
    }

    /// <summary>Runs one job (public for the tests).</summary>
    public async Task RunAsync(PrintJob job, CancellationToken stoppingToken)
    {
        if (job.Work is null) return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, job.Cancel.Token);
        var watch = Stopwatch.StartNew();
        job.State = PrintJobState.Running;
        job.StartedAt = DateTime.UtcNow;
        try
        {
            byte[] pdf;
            await using (var scope = _scopes.CreateAsyncScope())
                pdf = await job.Work(scope.ServiceProvider, () => { job.Step(); if (job.Done >= job.Total) job.State = PrintJobState.Building; }, linked.Token);
            linked.Token.ThrowIfCancellationRequested();

            var sealedBytes = _protector.Protect(pdf);
            Directory.CreateDirectory(Folder);
            var used = Directory.EnumerateFiles(Folder, "*.pdf.bin").Sum(f => new FileInfo(f).Length);
            if (used + sealedBytes.LongLength > Math.Max(1, _options.MaxTotalMB) * 1024L * 1024L)
            {
                _log.LogWarning("Print job {JobId} not saved: the print folder would pass {MaxMB} MB", job.Id, _options.MaxTotalMB);
                throw new PrintJobException("There is not enough space for the file now. Please try again later.");
            }
            var path = System.IO.Path.Combine(Folder, job.Id.ToString("N") + ".pdf.bin");
            await File.WriteAllBytesAsync(path, sealedBytes, CancellationToken.None);
            job.Path = path;
            job.Bytes = pdf.LongLength;
            job.Pages = ActivityAuditFilter.PdfPages(pdf);
            job.FinishedAt = DateTime.UtcNow;
            job.State = PrintJobState.Ready;
            Audit(job, ActivityOutcome.Success, watch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (job.Cancel.IsCancellationRequested || stoppingToken.IsCancellationRequested)
        {
            job.State = PrintJobState.Cancelled;
            job.FinishedAt = DateTime.UtcNow;
            Audit(job, ActivityOutcome.Failure, watch.ElapsedMilliseconds, "cancelled");
            if (job.Cancel.IsCancellationRequested) Forget(job);
        }
        catch (Exception ex)
        {
            job.State = PrintJobState.Failed;
            job.FinishedAt = DateTime.UtcNow;
            job.Error = ex is PrintJobException ? ex.Message : "The PDF could not be made. Please try again.";
            _log.LogError(ex, "Print job {JobId} ({Kind}, {Total} employees) failed", job.Id, job.Kind, job.Total);
            Audit(job, ActivityOutcome.Failure, watch.ElapsedMilliseconds, ex.GetType().Name);
        }
        finally { job.Work = null; }                        // the pages and the captured data can go
    }

    private void Audit(PrintJob job, string outcome, long ms, string? error = null) =>
        _activity?.Write(new BCSHRS.Services.AuditLogManager.ActivityEvent(ActivityCategory.DataAccess, "PrintJob." + job.State, outcome, TargetType: "PrintJob", TargetId: job.Id.ToString("N"),
            Details: $"kind={job.Kind}; employees={job.Total}; done={job.Done}; pages={job.Pages}; bytes={job.Bytes}; ms={ms}" + (error is null ? "" : "; error=" + error),
            UserName: job.Owner.UserName, UserType: TokenService.Desktop, CompanyCode: job.Owner.CompanyCode));
}

/// <summary>A job failure whose message may be shown to the admin.</summary>
public sealed class PrintJobException(string message) : Exception(message);
