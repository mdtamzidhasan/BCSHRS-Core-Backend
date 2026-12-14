using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BCSHRS.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace BCSHRS.Services.AuditLogManager;

/// <summary>Keeps an action out of the activity log: an admin preview that changes nothing (L4), or a GET of a <see cref="LogDataAccessAttribute"/> controller that shows no personal data (L7).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class NoActivityLogAttribute : Attribute;

/// <summary>
/// L7: every GET of this controller (or this action) that is not <see cref="NoActivityLogAttribute"/> writes one DataAccess row: who opened whose payslip, tax, PF, certificate, letter, cost or details,
/// and for a print the scope and the number of employees (<see cref="ActivityLogHttpExtensions.ActivityCount"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class LogDataAccessAttribute : Attribute;

/// <summary>
/// Only these fields of the action's arguments go to the data-change log (for big models full of personal data, e.g. the employee basic info).
/// A path is a property name, or names joined by dots for a nested object ("Transfer.EmpCode"); a list gives its count.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ActivityLogFieldsAttribute(params string[] paths) : Attribute
{
    public string[] Paths { get; } = paths;
}

/// <summary>
/// The activity log of the API actions (global MVC filter). L7: one DataAccess row for every GET of a <see cref="LogDataAccessAttribute"/> controller / action (scope as <c>scope=</c>,
/// the employees of a print as <c>employees=</c>, the size of a PDF as <c>bytes=</c>; a member's own reports name the member as the target).
/// L4: one DataChange row for every admin POST / PUT / DELETE / PATCH under <c>api/admin</c> (sign-in and password actions of <c>api/admin/auth</c> are logged by L3).
/// It is global, so a new admin action is logged without being touched. The action itself is not changed in any way.
/// <list type="bullet">
/// <item>Action = controller without "Admin" + "." + action, e.g. <c>EmployeeJob.SaveJobInfo</c>.</item>
/// <item>Outcome: 401/403 Denied; other 4xx/5xx or an exception Failure; a 200 answer with <c>saved</c>/<c>deleted</c>/<c>success</c> = false Failure; else Success.</item>
/// <item>Details: the key fields only (ids, codes, names, months, years, types, flags, counts, file name and size). Amounts, passwords, free text and anything that is not on the
/// allow list are never written; e-mail and phone are masked. The answer's message is added for a failure.</item>
/// </list>
/// The legacy field-by-field AuditLogs (employee basic/job, uploads) are still written as before by the services.
/// </summary>
public sealed class ActivityAuditFilter(IActivityLog log, ILogger<ActivityAuditFilter> logger, IConfiguration config) : IAsyncActionFilter
{
    private static readonly Regex PdfPage = new(@"/Type\s*/Page\b",RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>L8: the pages of a PDF (its page objects, "/Type /Page"; the PDFs of QuestPDF write them uncompressed).</summary>
    public static int PdfPages(byte[] pdf) => PdfPage.Matches(System.Text.Encoding.Latin1.GetString(pdf)).Count;

    private static readonly HashSet<string> Methods = new(StringComparer.OrdinalIgnoreCase) { "POST", "PUT", "DELETE", "PATCH" };

    // A name is written when it matches Allowed and not Denied. "Old" covers the rename pairs (SalaryCircleOld ...).
    private static readonly Regex Allowed = new(@"(Id|Ids|Code|Codes|Name|Month|MonthNo|Year|Type|Status|Old|From|To|Circle|Zone|Domain|Location|Sheet|SheetName|Col|Active|IsActive|IsApproved|Can[A-Z]\w*|Access|MonthlyAccess|Reprocess|Event|EventType|Operation|Sorting|Order|SortOrder|Group|Item|Mobile|Phone|Email|Part)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    // Denied works on the PascalCase words of the name, so "Sorting" is not caught by "tin" and "SalaryCircle" / "SalaryComponentGroup" stay allowed.
    private static readonly HashSet<string> DeniedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "passwords", "pass", "pwd", "confirm", "otp", "token", "secret", "captcha", "amount", "amounts", "value", "values", "allowance", "net", "gross",
        "remark", "remarks", "message", "messages", "comment", "comments", "text", "description", "body", "address", "nid", "tin", "account", "birth", "dob", "signature",
        "image", "photo", "content", "base64", "bytes", "father", "mother", "spouse", "nominee", "guardian", "blood", "religion"
    };
    private static readonly string[] TargetKeys = ["employeeCode", "employeeId", "empCode", "empId", "code", "id", "roleId", "roleName", "userName", "menuId", "groupName", "companyCode", "pfYear", "month"];
    private static readonly string[] ResultKeys = ["jobId", "saved", "deleted", "success", "count", "requested", "reviewed", "approved", "payrollStatus", "pfYear"];
    private const int MaxListItems = 20;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var category = CategoryOf(context);
        if (category is null)
        {
            await next();
            return;
        }

        var details = new List<string>();
        string? targetId = null;
        try { CollectArguments(context, details, ref targetId); } catch { /* never break the action for the log */ }
        // for a data access the target is a person (employee code / id); a month, PF year or company alone says nothing about whose data it was
        if (category == ActivityCategory.DataAccess && targetId is not null && TargetIndex(targetId) > Array.IndexOf(TargetKeys, "id")) targetId = null;
        // a member's own report: the member is the person whose data was opened
        if (category == ActivityCategory.DataAccess && targetId is null && context.HttpContext.User.FindFirst("employeeId")?.Value is { Length: > 0 } own
            && context.HttpContext.User.FindFirst("userType")?.Value == TokenService.Member)
            targetId = "employee:" + own;

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var executed = await next();
        watch.Stop();

        try
        {
            var http = context.HttpContext;
            var outcome = OutcomeOf(executed, out var resultParts);
            details.AddRange(resultParts);
            if (executed.Exception is { } ex && !executed.ExceptionHandled) details.Add("error=" + ex.GetType().Name);

            var descriptor = (ControllerActionDescriptor)context.ActionDescriptor;
            var controller = descriptor.ControllerName.StartsWith("Admin", StringComparison.Ordinal) ? descriptor.ControllerName[5..] : descriptor.ControllerName;
            details.Insert(0, $"{http.Request.Method} {http.Request.Path}");
            if (http.Items.TryGetValue(ActivityLogHttpExtensions.CountKey, out var count) && count is int n) details.Add($"employees={n}");
            // L8: the time of the action (for a PDF: making it), the pages of a PDF; a slow PDF is also a warning in the technical log
            details.Add($"ms={watch.ElapsedMilliseconds}");
            if (executed.Result is FileContentResult { ContentType: "application/pdf" } pdf)
            {
                var pages = PdfPages(pdf.FileContents);
                details.Add($"pages={pages}");
                if (watch.ElapsedMilliseconds >= config.GetValue("AppLog:SlowPdfMs", 10000))
                    logger.LogWarning("Slow PDF: {Path} took {ElapsedMs} ms, {Pages} pages, {Bytes} bytes", http.Request.Path.Value, watch.ElapsedMilliseconds, pages, pdf.FileContents.Length);
            }
            log.Write(new ActivityEvent(category, $"{controller}.{descriptor.ActionName}", outcome,
                TargetType: controller, TargetId: targetId, Details: string.Join("; ", details)));
        }
        catch { /* never break the action for the log */ }
    }

    /// <summary>Admin write actions under api/admin, except api/admin/auth and actions marked <see cref="NoActivityLogAttribute"/>.</summary>
    public static bool Applies(ActionExecutingContext context) => CategoryOf(context) == ActivityCategory.DataChange;

    /// <summary>DataChange (admin writes, L4), DataAccess (GET of a <see cref="LogDataAccessAttribute"/> action, L7) or null (not logged here).</summary>
    public static string? CategoryOf(ActionExecutingContext context)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor d) return null;
        if (d.MethodInfo.GetCustomAttribute<NoActivityLogAttribute>() is not null || d.ControllerTypeInfo.GetCustomAttribute<NoActivityLogAttribute>() is not null) return null;
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method))
            return d.MethodInfo.GetCustomAttribute<LogDataAccessAttribute>() is not null || d.ControllerTypeInfo.GetCustomAttribute<LogDataAccessAttribute>() is not null ? ActivityCategory.DataAccess : null;
        if (!Methods.Contains(method)) return null;
        var path = context.HttpContext.Request.Path.Value ?? "";
        if (!path.StartsWith("/api/admin/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/api/admin/auth", StringComparison.OrdinalIgnoreCase)) return null;
        return ActivityCategory.DataChange;
    }

    private static void CollectArguments(ActionExecutingContext context, List<string> details, ref string? targetId)
    {
        if (((ControllerActionDescriptor)context.ActionDescriptor).MethodInfo.GetCustomAttribute<ActivityLogFieldsAttribute>() is { } only)
        {
            foreach (var path in only.Paths)
            {
                var parts = path.Split('.');
                foreach (var argument in context.ActionArguments.Values)
                {
                    object? v = argument;
                    foreach (var part in parts)
                        v = v?.GetType().GetProperty(part, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)?.GetValue(v);
                    if (v is null) continue;
                    var name = parts[^1];
                    if (v is IEnumerable list and not string) details.Add($"{Camel(name)}.count={list.Cast<object?>().Count()}");
                    else if (IsSimple(v.GetType()))
                    {
                        var text = Format(name, v);
                        if (text.Length == 0) continue;
                        details.Add($"{Camel(name)}={text}");
                        var index = Array.IndexOf(TargetKeys, Camel(name));
                        if (index >= 0 && index < (targetId is null ? int.MaxValue : TargetIndex(targetId))) targetId = $"{Camel(name)}:{text}";
                    }
                    break;
                }
            }
            return;
        }

        foreach (var (name, value) in context.ActionArguments)
        {
            if (value is null || value is CancellationToken) continue;
            if (value is IFormFile file) { details.Add($"file={Path.GetFileName(file.FileName)} ({file.Length} bytes)"); continue; }
            // the scope of an admin print / list ("type" says what it is: all, department, employee …): the value is written as scope=
            if (name == "value" && IsSimple(value.GetType())) { var scope = Format(name, value); if (scope.Length > 0) details.Add("scope=" + scope); continue; }
            if (IsSimple(value.GetType())) { AddPair(name, value, details, ref targetId); continue; }
            if (value is IEnumerable list and not string) { AddList(name, list, details); continue; }
            foreach (var p in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0) continue;
                object? v;
                try { v = p.GetValue(value); } catch { continue; }
                if (v is null) continue;
                if (v is IFormFile f) { details.Add($"file={Path.GetFileName(f.FileName)} ({f.Length} bytes)"); continue; }
                if (IsSimple(v.GetType())) AddPair(p.Name, v, details, ref targetId);
                else if (v is IEnumerable l and not string) AddList(p.Name, l, details);
            }
        }
    }

    private static void AddPair(string name, object value, List<string> details, ref string? targetId)
    {
        if (!Writable(name, value)) return;
        var text = Format(name, value);
        if (string.IsNullOrEmpty(text)) return;
        details.Add($"{Camel(name)}={text}");
        var index = Array.IndexOf(TargetKeys, Camel(name));
        if (index >= 0 && index < (targetId is null ? int.MaxValue : TargetIndex(targetId))) targetId = $"{Camel(name)}:{text}";
    }

    // The target is the best key found: the earlier in TargetKeys, the better.
    private static int TargetIndex(string target)
    {
        var key = target.Split(':', 2)[0];
        var i = Array.IndexOf(TargetKeys, key);
        return i < 0 ? int.MaxValue : i;
    }

    private static void AddList(string name, IEnumerable list, List<string> details)
    {
        if (IsDenied(Pascal(name))) return;
        var items = list.Cast<object?>().ToList();
        var simple = items.Where(x => x is not null && IsSimple(x.GetType())).ToList();
        if (simple.Count == items.Count && items.Count > 0 && Allowed.IsMatch(Pascal(name)))
        {
            var shown = string.Join(",", simple.Take(MaxListItems).Select(x => Format(name, x!)));
            details.Add($"{Camel(name)}=[{shown}{(items.Count > MaxListItems ? ",…" : "")}] count={items.Count}");
        }
        else details.Add($"{Camel(name)}.count={items.Count}");
    }

    // A flag (bool) is always safe to write; other values need an allowed name.
    private static bool Writable(string name, object value) => (value is bool || Allowed.IsMatch(Pascal(name))) && !IsDenied(Pascal(name));

    /// <summary>True when one PascalCase word of the name is on the deny list (salary only when not SalaryCircle / SalaryComp / SalaryComponent / SalaryGroup).</summary>
    public static bool IsDenied(string name)
    {
        var words = Regex.Matches(name, "[A-Z]?[a-z0-9]+|[A-Z]+(?![a-z])").Select(m => m.Value.ToLowerInvariant()).ToArray();
        for (var i = 0; i < words.Length; i++)
        {
            if (DeniedWords.Contains(words[i])) return true;
            var nextWord = i + 1 < words.Length ? words[i + 1] : "";
            if (words[i] == "salary" && nextWord is not ("circle" or "comp" or "component" or "group")) return true;
            if (words[i] == "basic" && nextWord != "info") return true;
        }
        return false;
    }

    private static string Format(string name, object value)
    {
        var text = value switch
        {
            bool b => b ? "true" : "false",
            DateTime d => d.ToString("yyyy-MM-dd"),
            DateOnly d => d.ToString("yyyy-MM-dd"),
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
        if (name.EndsWith("Email", StringComparison.OrdinalIgnoreCase)) return ActivityLog.MaskEmail(text);
        if (name.EndsWith("Mobile", StringComparison.OrdinalIgnoreCase) || name.EndsWith("Phone", StringComparison.OrdinalIgnoreCase)) return ActivityLog.MaskPhone(text);
        text = text.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length > 80 ? text[..80] + "…" : text;
    }

    private static string OutcomeOf(ActionExecutedContext executed, out List<string> parts)
    {
        parts = [];
        if (executed.Exception is not null && !executed.ExceptionHandled) return ActivityOutcome.Failure;

        var status = executed.Result switch
        {
            IStatusCodeActionResult { StatusCode: { } s } => s,
            ObjectResult => 200,
            _ => executed.HttpContext.Response.StatusCode
        };
        if (executed.Result is ForbidResult) status = 403;
        if (executed.Result is ChallengeResult or UnauthorizedResult) status = 401;
        parts.Add($"status={status}");
        if (executed.Result is FileContentResult file) parts.Add($"bytes={file.FileContents.Length}");

        var value = (executed.Result as ObjectResult)?.Value;
        bool? failed = null;
        if (value is not null && !IsSimple(value.GetType()) && value is not IEnumerable)
        {
            foreach (var key in ResultKeys)
            {
                var p = value.GetType().GetProperty(key, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (p is null) continue;
                var v = p.GetValue(value);
                if (v is null) continue;
                parts.Add($"{key}={Format(key, v)}");
                if (v is false && key is "saved" or "deleted" or "success") failed = true;
            }
            if (status >= 400 || failed == true)
            {
                var m = value.GetType().GetProperty("message", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)?.GetValue(value) as string;
                if (!string.IsNullOrWhiteSpace(m)) parts.Add("message=" + (m.Length > 200 ? m[..200] + "…" : m).Replace(';', ','));
            }
        }
        else if (value is IEnumerable e and not string) parts.Add($"result.count={e.Cast<object?>().Count()}");

        if (status is 401 or 403) return ActivityOutcome.Denied;
        if (status >= 400 || failed == true) return ActivityOutcome.Failure;
        return ActivityOutcome.Success;
    }

    private static bool IsSimple(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(Guid) || t == typeof(DateTime) || t == typeof(DateOnly) || t == typeof(DateTimeOffset);
    }

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
    private static string Pascal(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}
