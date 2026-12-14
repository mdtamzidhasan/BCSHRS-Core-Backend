using System.Globalization;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Audit logging L5: the activity log (dbo.ActivityLog in BCSHRS_idp) for <b>super admins only</b> (active TT_SuperAdmin row, see <see cref="SuperAdminHandler"/>).
/// Not the legacy "Change Report" (<c>api/admin/audit-log-report</c>, field changes of employees), which stays as it is.
/// Times are stored in UTC and sent as UTC ("Z"). The <c>from</c> / <c>to</c> dates of a search are days in Bangladesh time (UTC+6, <c>ActivityLog:UtcOffsetMinutes</c>).
/// </summary>
[ApiController]
[Route("api/admin/activity-log")]
[Authorize(Policy = AuthServiceExtensions.DesktopAdminPolicy)]     // every action except "access" also needs SuperAdminPolicy
public class AdminActivityLogController(IdpDbContext db, IConfiguration config) : ControllerBase
{
    public const int MaxPageSize = 200;
    public const int DefaultDays = 7;
    public const int MaxDays = 400;

    private TimeSpan Offset => TimeSpan.FromMinutes(config.GetValue("ActivityLog:UtcOffsetMinutes", 360));

    /// <summary>
    /// Can the signed-in admin see the Audit Logs page? { superAdmin } — for the sidebar. Any desktop admin may ask; it never fails for a normal admin.
    /// </summary>
    [HttpGet("access")]
    public async Task<IActionResult> Access([FromServices] SuperAdminService superAdmins, CancellationToken ct) =>
        Ok(new { superAdmin = await superAdmins.IsSuperAdminAsync(User, ct) });

    /// <summary>The choices of the search form: categories, outcomes, user types, and the action names that are in the log.</summary>
    [HttpGet("filters"), Authorize(Policy = AuthServiceExtensions.SuperAdminPolicy)]
    public async Task<IActionResult> Filters(CancellationToken ct) => Ok(new
    {
        categories = new[] { ActivityCategory.Auth, ActivityCategory.Security, ActivityCategory.DataChange, ActivityCategory.DataAccess, ActivityCategory.Message, ActivityCategory.System },
        outcomes = new[] { ActivityOutcome.Success, ActivityOutcome.Failure, ActivityOutcome.Denied },
        userTypes = new[] { TokenService.Member, TokenService.Desktop },
        actions = await db.ActivityLog.AsNoTracking().Select(a => a.Action).Distinct().OrderBy(a => a).Take(500).ToListAsync(ct),
        retainDays = config.GetValue("ActivityLog:RetainDays", 365),
        maxPageSize = MaxPageSize,
    });

    public record SearchQuery(
        string? From = null, string? To = null, string? User = null, string? Company = null, string? Category = null, string? Action = null, string? Outcome = null,
        string? UserType = null, string? Ip = null, string? CorrelationId = null, string? Text = null, int Page = 1, int PageSize = 50);

    /// <summary>
    /// The rows, newest first, one page at a time: { total, page, pageSize, from, to, items: [ActivityLogEntry] }.
    /// <list type="bullet">
    /// <item>from / to: yyyy-MM-dd (both days included). Without them the last 7 days; at most 400 days at once. 400 { message } for a bad date.</item>
    /// <item>user, ip, text: "contains" (text looks in action, target, details and user). company, category, action, outcome, userType, correlationId: exact.</item>
    /// <item>page from 1; pageSize 1..200 (50).</item>
    /// </list>
    /// Every search is itself logged (DataAccess "ActivityLog.Search"), so the log shows who read it.
    /// </summary>
    [HttpGet, Authorize(Policy = AuthServiceExtensions.SuperAdminPolicy)]
    public async Task<IActionResult> Search([FromQuery] SearchQuery q, CancellationToken ct)
    {
        var today = DateTime.UtcNow.Add(Offset).Date;
        if (!TryDay(q.From, out var fromDay) || !TryDay(q.To, out var toDay)) return BadRequest(new { message = "Dates must be yyyy-MM-dd." });
        var to = toDay ?? today;
        var from = fromDay ?? to.AddDays(-(DefaultDays - 1));
        if (from > to) return BadRequest(new { message = "From must not be after To." });
        if ((to - from).TotalDays >= MaxDays) return BadRequest(new { message = $"Choose at most {MaxDays} days." });
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, MaxPageSize);

        var fromUtc = from - Offset;
        var toUtc = to.AddDays(1) - Offset;
        var rows = db.ActivityLog.AsNoTracking().Where(a => a.OccurredAt >= fromUtc && a.OccurredAt < toUtc);
        if (Has(q.User)) rows = rows.Where(a => a.UserName != null && EF.Functions.Like(a.UserName, Contains(q.User!)));
        if (Has(q.Ip)) rows = rows.Where(a => a.IpAddress != null && EF.Functions.Like(a.IpAddress, Contains(q.Ip!)));
        if (Has(q.Company)) rows = rows.Where(a => a.CompanyCode == q.Company!.Trim());
        if (Has(q.Category)) rows = rows.Where(a => a.Category == q.Category!.Trim());
        if (Has(q.Action)) rows = rows.Where(a => a.Action == q.Action!.Trim());
        if (Has(q.Outcome)) rows = rows.Where(a => a.Outcome == q.Outcome!.Trim());
        if (Has(q.UserType)) rows = rows.Where(a => a.UserType == q.UserType!.Trim());
        if (Has(q.CorrelationId)) rows = rows.Where(a => a.CorrelationId == q.CorrelationId!.Trim());
        if (Has(q.Text))
        {
            var like = Contains(q.Text!);
            rows = rows.Where(a => EF.Functions.Like(a.Action, like) || (a.TargetId != null && EF.Functions.Like(a.TargetId, like))
                || (a.Details != null && EF.Functions.Like(a.Details, like)) || (a.UserName != null && EF.Functions.Like(a.UserName, like)));
        }

        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        foreach (var i in items) i.OccurredAt = DateTime.SpecifyKind(i.OccurredAt, DateTimeKind.Utc);

        HttpContext.Audit(new ActivityEvent(ActivityCategory.DataAccess, "ActivityLog.Search", ActivityOutcome.Success, TargetType: "ActivityLog",
            Details: Describe(q, from, to, page, total)));
        return Ok(new { total, page, pageSize, from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd"), items });
    }

    private static bool Has(string? s) => !string.IsNullOrWhiteSpace(s);

    private static bool TryDay(string? s, out DateTime? day)
    {
        day = null;
        if (string.IsNullOrWhiteSpace(s)) return true;
        if (!DateTime.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        day = d;
        return true;
    }

    /// <summary>A LIKE pattern that finds the text anywhere; % _ [ in the text are taken literally.</summary>
    public static string Contains(string text) =>
        "%" + text.Trim().Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";

    private static string Describe(SearchQuery q, DateTime from, DateTime to, int page, int total)
    {
        var parts = new List<string> { $"from={from:yyyy-MM-dd}", $"to={to:yyyy-MM-dd}" };
        void Add(string name, string? v) { if (Has(v)) parts.Add($"{name}={(v!.Length > 60 ? v[..60] : v).Trim()}"); }
        Add("user", q.User); Add("company", q.Company); Add("category", q.Category); Add("action", q.Action); Add("outcome", q.Outcome);
        Add("userType", q.UserType); Add("ip", q.Ip); Add("correlationId", q.CorrelationId); Add("text", q.Text);
        parts.Add($"page={page}");
        parts.Add($"total={total}");
        return string.Join("; ", parts);
    }
}
