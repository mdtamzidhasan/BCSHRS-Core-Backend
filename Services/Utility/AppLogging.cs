using System.Diagnostics;
using System.Security.Claims;
using Serilog;
using Serilog.Formatting.Compact;

namespace BCSHRS.Services.Utility;

/// <summary>
/// The technical log of the API (NEW, the legacy only had the tiny log4net file, see <see cref="FileLoggerProvider"/>): every log line of the app goes, as one JSON line, to a file that
/// rolls every day and is deleted after <c>AppLog:RetainDays</c> (90). Serilog is added NEXT TO the normal providers (console, the legacy file when it is switched on), so nothing that
/// logged before stops; the levels of <c>Logging:LogLevel</c> still decide what is written.
/// Settings: <c>AppLog:Enabled</c> (true), <c>AppLog:Path</c> ("logs/bcshrs-api-.json", relative = under the content root; on the server put it OUTSIDE the site, e.g. D:\BCSHRS\logs\bcshrs-api-.json),
/// <c>AppLog:RetainDays</c> (90), <c>AppLog:FileSizeLimitMB</c> (100; a bigger day continues in a second file of that day).
/// Never logged: passwords, OTP codes, tokens, query strings, request or response bodies.
/// </summary>
public static class AppLogging
{
    public const string DefaultPath = "logs/bcshrs-api-.json";
    public const string CorrelationHeader = "X-Correlation-Id";

    /// <summary>Adds the daily JSON log file. Returns the full path pattern of the file, or null when it is switched off.</summary>
    public static string? AddBcshrsAppLog(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        // L8: the time of every SQL command (slow ones are warnings; the request line gets the count and total) - also without the file, on the console
        builder.Services.AddHostedService<SqlTiming>();
        if (!config.GetValue("AppLog:Enabled", true)) return null;
        var path = config["AppLog:Path"];
        if (string.IsNullOrWhiteSpace(path)) path = DefaultPath;
        if (!Path.IsPathRooted(path)) path = Path.Combine(builder.Environment.ContentRootPath, path);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var lc = new LoggerConfiguration();
        // the same levels as Logging:LogLevel (Default + one override per category), so the file holds what the console holds
        var levels = config.GetSection("Logging:LogLevel");
        lc.MinimumLevel.Is(ToSerilog(levels["Default"]) ?? Serilog.Events.LogEventLevel.Information);
        foreach (var c in levels.GetChildren())
            if (c.Key != "Default" && ToSerilog(c.Value) is { } l) lc.MinimumLevel.Override(c.Key, l);
        var logger = lc
            // never in the file, whatever Logging:LogLevel says: ASP.NET's own "Request starting GET /x?query" lines carry the query string (tokens, passwords in a link);
            // the BCSHRS.Request line above replaces them
            .MinimumLevel.Override("Microsoft.AspNetCore.Hosting.Diagnostics", Serilog.Events.LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.AspNetCore.HttpLogging", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("App", "BCSHRS-API")
            .WriteTo.File(new CompactJsonFormatter(), path,
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                fileSizeLimitBytes: Math.Max(1, config.GetValue("AppLog:FileSizeLimitMB", 100)) * 1024L * 1024L,
                retainedFileCountLimit: null,
                retainedFileTimeLimit: TimeSpan.FromDays(Math.Max(1, config.GetValue("AppLog:RetainDays", 90))),
                shared: true)                                                         // shared: a second process (an overlapping IIS recycle) can still write
            .CreateLogger();
        builder.Logging.AddSerilog(logger, dispose: true);
        return path;
    }

    /// <summary>
    /// One line per request: method, path (WITHOUT the query string), status, time in ms, user, user type, company, client IP and a correlation id. The id is also sent back in the
    /// <c>X-Correlation-Id</c> header and is on every log line written while the request runs (also the unhandled-error line of the exception handler), so one request can be followed
    /// from start to end. Put it right after UseForwardedHeaders (the real client IP) and before the error pages (it must see the final status).
    /// </summary>
    public static IApplicationBuilder UseBcshrsRequestLog(this IApplicationBuilder app)
    {
        var log = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("BCSHRS.Request");
        return app.Use(async (context, next) =>
        {
            var id = NewCorrelationId();
            context.TraceIdentifier = id;
            context.Response.OnStarting(() => { context.Response.Headers[CorrelationHeader] = id; return Task.CompletedTask; });
            var ip = context.Connection.RemoteIpAddress?.ToString() ?? "";
            using var scope = log.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id, ["ClientIp"] = ip });
            var watch = Stopwatch.StartNew();
            var sql = SqlTiming.Current = new SqlStats();
            var failed = false;
            try { await next(); }
            catch { failed = true; throw; }
            finally
            {
                watch.Stop();
                var status = failed ? StatusCodes.Status500InternalServerError : context.Response.StatusCode;
                var user = context.User;
                var name = user.FindFirstValue("name") ?? user.Identity?.Name ?? "";
                var level = status >= 500 ? LogLevel.Error : status is 401 or 403 or 429 ? LogLevel.Warning : LogLevel.Information;
                log.Log(level, "HTTP {Method} {Path} -> {StatusCode} in {ElapsedMs} ms (user {UserName}, {UserType}, company {CompanyCode}; SQL {SqlCount} in {SqlMs} ms)",
                    context.Request.Method, context.Request.Path.Value ?? "", status, watch.ElapsedMilliseconds,
                    name, user.FindFirstValue("userType") ?? "", user.FindFirstValue("companyCode") ?? "", sql.Count, sql.ElapsedMs);
                SqlTiming.Current = null;
            }
        });
    }

    /// <summary>A Logging:LogLevel value (Trace, Debug, Information, Warning, Error, Critical, None) as a Serilog level; None = Fatal (nearly nothing). Null when empty or unknown.</summary>
    internal static Serilog.Events.LogEventLevel? ToSerilog(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "trace" => Serilog.Events.LogEventLevel.Verbose,
        "debug" => Serilog.Events.LogEventLevel.Debug,
        "information" => Serilog.Events.LogEventLevel.Information,
        "warning" => Serilog.Events.LogEventLevel.Warning,
        "error" => Serilog.Events.LogEventLevel.Error,
        "critical" or "none" => Serilog.Events.LogEventLevel.Fatal,
        _ => null,
    };

    /// <summary>A short random id (12 hex characters): unique enough to find one request in the log, never taken from the client.</summary>
    public static string NewCorrelationId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>Startup lines: where the log goes and the settings that are risky in production (OTP off, no mail server, no log file).</summary>
    public static void LogStartup(WebApplication app, string? logPath)
    {
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("BCSHRS.Startup");
        var config = app.Configuration;
        log.LogInformation("BCSHRS API started in {Environment}; log file {LogPath}", app.Environment.EnvironmentName, logPath ?? "(off)");
        if (logPath is null) log.LogWarning("The log file is switched off (AppLog:Enabled = false).");
        if (!config.GetValue("Otp:Enabled", true)) log.LogWarning("OTP is switched off (Otp:Enabled = false): sign-in asks no one-time code.");
        if (string.IsNullOrWhiteSpace(config["Email:Host"])) log.LogWarning("No mail server is set (Email:Host): e-mails (verification, OTP, contact) are not sent.");
        // the activity log (L2) gets one row per start: shows in the Audit Logs that the API was restarted (and that the table is written)
        app.Services.GetService<BCSHRS.Services.AuditLogManager.IActivityLog>()?.Write(new BCSHRS.Services.AuditLogManager.ActivityEvent(
            BCSHRS.Data.ActivityCategory.System, "ApiStart", BCSHRS.Data.ActivityOutcome.Success, Details: $"Environment {app.Environment.EnvironmentName}, machine {Environment.MachineName}"));
    }
}
