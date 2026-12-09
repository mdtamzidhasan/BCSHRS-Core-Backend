using System.Text;

namespace BCSHRS.Services.Utility;

/// <summary>
/// The legacy log file (log4net <c>RollingFileAppender</c> "BCSHRS_Log" in Web.config: <c>C:\Temp\nSightsLog.log</c>, 500 KB, 2 backups, pattern "%date %level %logger - %message%newline", and the switch
/// <c>DetailLog</c> that lets Debug messages through). Settings: <c>Logging:File:Path</c> (empty = no file, as when the legacy folder did not exist), <c>Logging:File:MaxSizeKB</c> (500),
/// <c>Logging:File:MaxBackups</c> (2), <c>Logging:File:DetailLog</c> (true as in the legacy Web.config; false drops Debug and Trace).
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _path;
    private readonly long _maxBytes;
    private readonly int _backups;
    private readonly bool _detail;
    private readonly object _lock = new();

    public FileLoggerProvider(string path, int maxSizeKb = 500, int maxBackups = 2, bool detailLog = true)
    {
        _path = path;
        _maxBytes = Math.Max(1, maxSizeKb) * 1024L;
        _backups = Math.Max(0, maxBackups);
        _detail = detailLog;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);
    public void Dispose() { }

    /// <summary>The legacy line: date, level, logger, message (an exception follows on the next lines).</summary>
    public static string Format(DateTime now, LogLevel level, string category, string message, Exception? ex)
    {
        var name = level switch { LogLevel.Trace or LogLevel.Debug => "DEBUG", LogLevel.Information => "INFO", LogLevel.Warning => "WARN", LogLevel.Error or LogLevel.Critical => "ERROR", _ => "INFO" };
        var sb = new StringBuilder().Append(now.ToString("yyyy-MM-dd HH:mm:ss,fff")).Append(' ').Append(name).Append(' ').Append(category).Append(" - ").Append(message);
        if (ex is not null) sb.AppendLine().Append(ex);
        return sb.AppendLine().ToString();
    }

    private void Write(string text)
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(_path) && new FileInfo(_path).Length >= _maxBytes) Roll();
                File.AppendAllText(_path, text);
            }
            catch (IOException) { }              // the log must never break a request
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>maxSizeRollBackups: file.1 is the newest backup.</summary>
    private void Roll()
    {
        if (_backups == 0) { File.Delete(_path); return; }
        var last = $"{_path}.{_backups}";
        if (File.Exists(last)) File.Delete(last);
        for (var i = _backups - 1; i >= 1; i--)
            if (File.Exists($"{_path}.{i}")) File.Move($"{_path}.{i}", $"{_path}.{i + 1}");
        File.Move(_path, $"{_path}.1");
    }

    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level != LogLevel.None && (owner._detail || level >= LogLevel.Information);
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            owner.Write(Format(DateTime.Now, level, category, formatter(state, exception), exception));
        }
    }
}
