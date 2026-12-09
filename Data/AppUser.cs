using Microsoft.AspNetCore.Identity;

namespace BCSHRS.Data;

/// <summary>
/// ASP.NET Core Identity user, table dbo.AspNetUsers in BCSHRS_idp (Guid key = legacy aspnet_Users.UserId).
/// The extra columns carry what Identity has no equivalent for; see docs/AUTH-MIGRATION-MAPPING.md.
/// </summary>
public class AppUser : IdentityUser<Guid>
{
    // Legacy credential (SHA1 + salt, base64). PasswordHash stays NULL until the first successful login
    // (lazy migration: verify the legacy hash, store the Identity hash, clear these two).
    public string? LegacyPasswordHash { get; set; }
    public string? LegacySalt { get; set; }
    public int? LegacyPasswordFormat { get; set; }

    public bool IsApproved { get; set; }              // legacy aspnet_Membership.IsApproved (login requires 1)

    public string? EmployeeId { get; set; }           // legacy UserDetails.EmployeeId
    public string? CompanyId { get; set; }            // legacy UserDetails.CompanyId (= CompanyProfile.company_code)

    public DateTime? CreateDate { get; set; }
    public DateTime? LastLoginDate { get; set; }
    public DateTime? LastPasswordChangedDate { get; set; }   // 90-day password expiry rule
    public DateTime? LastLockoutDate { get; set; }
    public DateTime? LastActivityDate { get; set; }          // legacy aspnet_Users.LastActivityDate (set with LastLoginDate at a successful login)
    public string? Comment { get; set; }                     // legacy aspnet_Membership.Comment (edited by an admin)

    // Start of the sliding 20-minute window of the legacy lock counter (aspnet_Membership.FailedPasswordAttemptWindowStart). NULL = none.
    public DateTime? FailedPasswordAttemptWindowStart { get; set; }
}
