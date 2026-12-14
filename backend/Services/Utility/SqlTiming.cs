using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.Utility;

/// <summary>The SQL work of one request: number of commands and their total time (filled by <see cref="SqlTiming"/>, written on the request line).</summary>
public sealed class SqlStats
{
    private int _count;
    private long _ticks;
    public int Count => _count;
    public long ElapsedMs => (long)(Interlocked.Read(ref _ticks) * 1000.0 / Stopwatch.Frequency);
    private readonly ConcurrentDictionary<Guid, byte> _seen = new();
    /// <summary>Counts a command once, even when two timers (a test process can host several) both see its end.</summary>
    internal void Add(Guid operation, long ticks) { if (!_seen.TryAdd(operation, 0)) return; Interlocked.Increment(ref _count); Interlocked.Add(ref _ticks, ticks); }
}

/// <summary>
/// Audit logging L8: the time of every SQL command, through the SqlClient DiagnosticListener ("SqlClientDiagnosticListener", events WriteCommandBefore / After / Error).
/// Nothing in the data code changes. A command slower than <c>AppLog:SlowSqlMs</c> (1000) is a Warning line "BCSHRS.Sql" with the procedure name (or the first 120 characters of a text command), the time
/// and the correlation id of the request; a failed command is a Warning line with the error number. Parameter VALUES are never written. The request line gets the count and total time (<see cref="Current"/>).
/// </summary>
public sealed class SqlTiming : IHostedService, IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
{
    public const string ListenerName = "SqlClientDiagnosticListener";
    private const string Before = "Microsoft.Data.SqlClient.WriteCommandBefore";
    private const string After = "Microsoft.Data.SqlClient.WriteCommandAfter";
    private const string Error = "Microsoft.Data.SqlClient.WriteCommandError";

    private static readonly AsyncLocal<SqlStats?> CurrentStats = new();
    /// <summary>The SQL counter of the running request (null outside a request). Set by the request-log middleware.</summary>
    public static SqlStats? Current { get => CurrentStats.Value; set => CurrentStats.Value = value; }

    private readonly ILogger _log;
    private readonly long _slowTicks;
    private readonly ConcurrentDictionary<Guid, long> _started = new();
    private readonly List<IDisposable> _subscriptions = [];
    private IDisposable? _all;

    public SqlTiming(ILoggerFactory logs, IConfiguration config)
    {
        _log = logs.CreateLogger("BCSHRS.Sql");
        SlowMs = Math.Max(1, config.GetValue("AppLog:SlowSqlMs", 1000));
        _slowTicks = SlowMs * Stopwatch.Frequency / 1000;
    }

    public int SlowMs { get; }

    public Task StartAsync(CancellationToken cancellationToken) { _all = DiagnosticListener.AllListeners.Subscribe(this); return Task.CompletedTask; }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _all?.Dispose();
        lock (_subscriptions) { foreach (var s in _subscriptions) s.Dispose(); _subscriptions.Clear(); }
        return Task.CompletedTask;
    }

    void IObserver<DiagnosticListener>.OnNext(DiagnosticListener listener)
    {
        if (listener.Name != ListenerName) return;
        lock (_subscriptions) _subscriptions.Add(listener.Subscribe(this));
    }

    void IObserver<KeyValuePair<string, object?>>.OnNext(KeyValuePair<string, object?> e)
    {
        try
        {
            if (e.Key is not (Before or After or Error) || e.Value is not IReadOnlyList<KeyValuePair<string, object>> payload) return;
            var id = Get<Guid>(payload, "OperationId");
            if (e.Key == Before) { _started[id] = Stopwatch.GetTimestamp(); return; }
            if (!_started.TryRemove(id, out var start)) return;
            var ticks = Stopwatch.GetTimestamp() - start;
            Current?.Add(id, ticks);
            var command = Get<SqlCommand>(payload, "Command");
            if (e.Key == Error)
            {
                var ex = Get<Exception>(payload, "Exception");
                _log.LogWarning("SQL failed after {ElapsedMs} ms: {Command} ({Error} {Number})", Ms(ticks), Name(command), ex?.GetType().Name, (ex as SqlException)?.Number);
            }
            else if (ticks >= _slowTicks)
                _log.LogWarning("Slow SQL: {Command} took {ElapsedMs} ms (limit {SlowMs} ms)", Name(command), Ms(ticks), SlowMs);
        }
        catch { /* the log never breaks a query */ }
    }

    private static long Ms(long ticks) => (long)(ticks * 1000.0 / Stopwatch.Frequency);

    private static T? Get<T>(IReadOnlyList<KeyValuePair<string, object>> payload, string key)
    {
        foreach (var kv in payload) if (kv.Key == key && kv.Value is T t) return t;
        return default;
    }

    /// <summary>The procedure name, or the start of a text command (one line). Never the parameter values.</summary>
    public static string Name(SqlCommand? command)
    {
        if (command is null) return "?";
        var text = (command.CommandText ?? "").ReplaceLineEndings(" ").Trim();
        while (text.Contains("  ")) text = text.Replace("  ", " ");
        if (command.CommandType == CommandType.StoredProcedure) return "proc " + text;
        return text.Length > 120 ? text[..120] + "…" : text;
    }

    void IObserver<DiagnosticListener>.OnCompleted() { }
    void IObserver<DiagnosticListener>.OnError(Exception error) { }
    void IObserver<KeyValuePair<string, object?>>.OnCompleted() { }
    void IObserver<KeyValuePair<string, object?>>.OnError(Exception error) { }
}
