namespace BCSHRS.Data;

/// <summary>dbo.RefreshTokens: only the SHA-256 of a refresh token is stored. Tokens of one login form a family (rotation).</summary>
public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }                 // a member (AspNetUsers) ...
    public string? DesktopUser { get; set; }            // ... or a desktop admin (HRPack TT_USERS.usr) - exactly one is set
    public string? DesktopCompany { get; set; }         // company code of the desktop login
    public Guid FamilyId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }      // UTC
    public DateTime ExpiresAt { get; set; }      // UTC
    public DateTime? RevokedAt { get; set; }
    public Guid? ReplacedById { get; set; }
    public string? CreatedByIp { get; set; }
}

/// <summary>dbo.OtpChallenges: one-time-code challenge of a login or a forgot-password request. The code itself is never stored.</summary>
public class OtpChallenge
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public string? DesktopUser { get; set; }
    public string? DesktopCompany { get; set; }
    public string Purpose { get; set; } = "";    // "login" | "forgot"
    public string? Channel { get; set; }         // "Email" | "Mobile"
    public string? CodeHash { get; set; }
    public DateTime CreatedAt { get; set; }      // UTC
    public DateTime ExpiresAt { get; set; }      // UTC
    public int SendCount { get; set; }
    public int FailedAttempts { get; set; }
    public DateTime? ConsumedAt { get; set; }
}

/// <summary>
/// dbo.AdminPasswordResetRequests: the "reset request" of an admin (desktop user) after the verification code, valid 30 minutes, once.
/// Legacy: Membership.dbo.aspnet_Users_Password_Reset_Admin (UserId column held the TT_USERS name).
/// </summary>
public class AdminPasswordResetRequest
{
    public int Id { get; set; }
    public string UserName { get; set; } = "";        // TT_USERS.usr
    public Guid SessionId { get; set; }               // the id the client sends back
    public DateTime RequestDate { get; set; }         // UTC
    public bool IsUsed { get; set; }
}
