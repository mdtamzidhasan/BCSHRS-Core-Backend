using BCSHRS.Data;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using BCSHRS.Controllers.Account;
using BCSHRS.Controllers.Admin;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace BCSHRS.Security;

/// <summary>
/// New (not in the legacy, which had no limit at all): rate limits of the public sign-in pages. Section "RateLimit" of the configuration.
/// Two layers, so that an office where every employee comes from ONE public IP is never blocked by its colleagues:
///   1. per ACCOUNT (the real protection): login, forgot password and registration count the typed user name / company + employee; the codes an account can get per hour are counted in the
///      database (Otp:MaxSendsPerAccountPerHour). One person's limit never touches another person.
///   2. per IP, LOOSE: only against one machine flooding the public endpoints (thousands of requests). The default lets an office of hundreds sign in at 9 o'clock; ExemptIps lists IPs
///      (the office's public IP) that are never counted.
/// </summary>
public class RateLimitOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Per IP, all public auth endpoints together (login, codes, forgot password, registration, captcha, Help page). Not refresh / logout (they need a valid token anyway).</summary>
    public int IpPermitLimit { get; set; } = 2000;
    public int IpWindowMinutes { get; set; } = 5;
    /// <summary>IPs never limited per IP (e.g. the office's public IP). The per-account limits still apply.</summary>
    public string[] ExemptIps { get; set; } = [];

    /// <summary>Sign-in tries per user name (member) / company + user name (admin). The lock after 5 wrong passwords stays; this stops parallel bursts before the lock counts them.</summary>
    public int LoginPerAccount { get; set; } = 10;
    public int LoginWindowMinutes { get; set; } = 10;

    /// <summary>"Forgot password" starts per typed user name / e-mail.</summary>
    public int ForgotStartPerAccount { get; set; } = 5;
    public int ForgotStartWindowMinutes { get; set; } = 10;

    /// <summary>Registration tries per company code + employee id.</summary>
    public int RegisterPerEmployee { get; set; } = 5;
    public int RegisterWindowMinutes { get; set; } = 60;

    /// <summary>Help (Quick contact) requests per IP per hour (the page also has 3 per person in 10 minutes). Was 10: too low for an office behind one IP.</summary>
    public int QuickContactPerIpPerHour { get; set; } = 100;
}

/// <summary>Counters per key in fixed windows, in memory (one server). Thread-safe: parallel requests cannot pass the limit together.</summary>
public class AccountRateLimiter
{
    private sealed class Window { public DateTime Start; public int Count; }

    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private long _calls;

    public AccountRateLimiter(TimeProvider time) => _time = time;

    /// <summary>True = allowed (and counted). False = over the limit; retryAfter = when the window ends.</summary>
    public bool TryAcquire(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (limit <= 0) return true;
        var now = _time.GetUtcNow().UtcDateTime;
        if (Interlocked.Increment(ref _calls) % 1000 == 0) Prune(now, window);

        var w = _windows.GetOrAdd(key, _ => new Window { Start = now });
        lock (w)
        {
            if (now - w.Start >= window) { w.Start = now; w.Count = 0; }
            if (w.Count >= limit) { retryAfter = w.Start + window - now; return false; }
            w.Count++;
            return true;
        }
    }

    private void Prune(DateTime now, TimeSpan window)
    {
        var oldest = now - (window > TimeSpan.FromHours(1) ? window : TimeSpan.FromHours(1));
        foreach (var (key, w) in _windows)
            if (w.Start < oldest) _windows.TryRemove(key, out _);
    }
}

public enum AccountLimit { MemberLogin, AdminLogin, MemberForgotStart, AdminForgotStart, Register }

/// <summary>Per-account limit of an action. Runs after model binding/validation; the key comes from the request body. Without RateLimiter / disabled: no limit (tests that build their own host).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AccountRateLimitAttribute(AccountLimit kind) : ActionFilterAttribute
{
    public const string Message = "Too many requests. Please wait a few minutes and try again.";

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var services = context.HttpContext.RequestServices;
        var limiter = services.GetService<AccountRateLimiter>();
        var opt = services.GetService<IOptions<RateLimitOptions>>()?.Value;
        if (limiter is null || opt is null || !opt.Enabled) return;

        var arg = context.ActionArguments.Values.FirstOrDefault();
        var (key, limit, minutes) = (kind, arg) switch
        {
            (AccountLimit.MemberLogin, LoginRequest r) => ("login:m:" + Norm(r.UserName), opt.LoginPerAccount, opt.LoginWindowMinutes),
            (AccountLimit.AdminLogin, AdminLoginRequest r) => ("login:a:" + Norm(r.CompanyCode) + ":" + Norm(r.UserName), opt.LoginPerAccount, opt.LoginWindowMinutes),
            (AccountLimit.MemberForgotStart, ForgotStartRequest r) => ("forgot:m:" + Norm(r.UserNameOrEmail), opt.ForgotStartPerAccount, opt.ForgotStartWindowMinutes),
            (AccountLimit.AdminForgotStart, AdminForgotStartRequest r) => ("forgot:a:" + Norm(r.UserName), opt.ForgotStartPerAccount, opt.ForgotStartWindowMinutes),
            (AccountLimit.Register, RegistrationRequest r) => ("register:" + Norm(r.CompanyCode) + ":" + Norm(r.EmployeeId), opt.RegisterPerEmployee, opt.RegisterWindowMinutes),
            _ => (null, 0, 0),
        };
        if (key is null) return;

        if (!limiter.TryAcquire(key, limit, TimeSpan.FromMinutes(minutes), out var retry))
        {
            context.Result = TooMany(context.HttpContext, retry);
            // audit log (L3): which account was hammered (the key holds the typed user name / company / employee, never a password)
            context.HttpContext.Audit(new ActivityEvent(ActivityCategory.Security, "RateLimited", ActivityOutcome.Denied, "Account", key,
                $"Too many tries for this account: more than {limit} in {minutes} minutes ({kind}).", UserName: key.Split(':').Last()));
        }
    }

    private static string Norm(string? s) => (s ?? "").Trim().ToUpperInvariant();

    internal static IActionResult TooMany(HttpContext http, TimeSpan retry)
    {
        http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        return new ObjectResult(new { message = Message }) { StatusCode = StatusCodes.Status429TooManyRequests };
    }
}

public static class RateLimitingExtensions
{
    /// <summary>Name of the per-IP policy; put [EnableRateLimiting(RateLimitingExtensions.PublicIp)] on the public endpoints.</summary>
    public const string PublicIp = "public-ip";

    public static IServiceCollection AddBcshrsRateLimiting(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<RateLimitOptions>(config.GetSection("RateLimit"));
        services.AddSingleton<AccountRateLimiter>();
        var opt = config.GetSection("RateLimit").Get<RateLimitOptions>() ?? new RateLimitOptions();
        var exempt = opt.ExemptIps.Select(s => IPAddress.TryParse(s.Trim(), out var ip) ? ip : null).OfType<IPAddress>().Select(Canonical).ToHashSet();

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (ctx, ct) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                    ctx.HttpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await ctx.HttpContext.Response.WriteAsJsonAsync(new { message = AccountRateLimitAttribute.Message }, ct);
                // audit log (L3): one address sent too many requests to the public endpoints
                ctx.HttpContext.Audit(new ActivityEvent(ActivityCategory.Security, "RateLimited", ActivityOutcome.Denied, "IpAddress",
                    ctx.HttpContext.Connection.RemoteIpAddress?.ToString(), $"Too many requests from this address to {ctx.HttpContext.Request.Path.Value}."));
            };
            o.AddPolicy(PublicIp, http =>
            {
                var ip = http.Connection.RemoteIpAddress is { } a ? Canonical(a) : null;
                if (!opt.Enabled || opt.IpPermitLimit <= 0 || (ip is not null && exempt.Contains(ip)))
                    return RateLimitPartition.GetNoLimiter("none");
                return RateLimitPartition.GetFixedWindowLimiter(ip?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = opt.IpPermitLimit, Window = TimeSpan.FromMinutes(Math.Max(1, opt.IpWindowMinutes)), QueueLimit = 0,
                });
            });
        });
        return services;
    }

    /// <summary>An IPv4 address that came as IPv6 (::ffff:1.2.3.4) is the same address.</summary>
    private static IPAddress Canonical(IPAddress ip) => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
}
