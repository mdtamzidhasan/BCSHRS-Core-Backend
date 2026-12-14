namespace BCSHRS.Data;

/// <summary>One row of dbo.ActivityLog in BCSHRS_idp (sql/10_activity_log.sql): who did what, when and from where. Never a password, OTP code, token or salary amount.</summary>
public class ActivityLogEntry
{
    public long Id { get; set; }
    public DateTime OccurredAt { get; set; }              // UTC
    public string Category { get; set; } = "";            // see ActivityCategory
    public string Action { get; set; } = "";
    public string Outcome { get; set; } = "";             // see ActivityOutcome
    public string? UserName { get; set; }
    public string? UserType { get; set; }                 // member, desktop, or null
    public string? CompanyCode { get; set; }
    public string? TargetType { get; set; }
    public string? TargetId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string? CorrelationId { get; set; }
}

/// <summary>The kinds of activity (dbo.ActivityLog.Category).</summary>
public static class ActivityCategory
{
    public const string Auth = "Auth";                    // sign in / out, OTP, register, password and user-name changes
    public const string Security = "Security";            // lock, token reuse, rate limit, permission denied
    public const string DataChange = "DataChange";        // an admin saved, uploaded, approved or deleted something
    public const string DataAccess = "DataAccess";        // someone opened personal data (payslip, tax, PF, ...)
    public const string Message = "Message";              // e-mail / SMS sent or failed, contact forms
    public const string System = "System";                // start, configuration
}

/// <summary>How it ended (dbo.ActivityLog.Outcome).</summary>
public static class ActivityOutcome
{
    public const string Success = "Success";
    public const string Failure = "Failure";
    public const string Denied = "Denied";
}
