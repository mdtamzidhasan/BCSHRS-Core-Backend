using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Data;

/// <summary>
/// EF Core context for the ASP.NET Core Identity tables ONLY (AspNetUsers, AspNetRoles, AspNetUserRoles, AspNetUserClaims,
/// AspNetRoleClaims, AspNetUserLogins, AspNetUserTokens). The legacy-named tables (CompanyProfile, tbl_RoleWebMenu, ...) are
/// used through plain ADO.NET and are not mapped here.
///
/// The schema is owned by the SQL scripts in sql/ (do NOT run "dotnet ef database update" against BCSHRS_idp: the tables already exist).
/// </summary>
public class IdpDbContext : IdentityDbContext<AppUser, AppRole, Guid>
{
    public IdpDbContext(DbContextOptions<IdpDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);   // default AspNet* table and column names

        // must match sql/01_create_identity_schema.sql exactly
        b.Entity<AppUser>(e =>
        {
            e.Property(x => x.LegacyPasswordHash).HasMaxLength(128);
            e.Property(x => x.LegacySalt).HasMaxLength(128);
            e.Property(x => x.EmployeeId).HasMaxLength(50).IsUnicode(false);
            e.Property(x => x.CompanyId).HasMaxLength(50).IsUnicode(false);
            e.HasIndex(x => x.EmployeeId);
        });

        b.Entity<AppRole>(e => e.Property(x => x.Description).HasMaxLength(256));

        b.Entity<RefreshToken>(e =>
        {
            e.ToTable("RefreshTokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasDefaultValueSql("NEWSEQUENTIALID()");
            e.Property(x => x.TokenHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
            e.Property(x => x.CreatedByIp).HasMaxLength(45).IsUnicode(false);
            e.Property(x => x.DesktopUser).HasMaxLength(50);
            e.Property(x => x.DesktopCompany).HasMaxLength(50).IsUnicode(false);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
        });

        b.Entity<OtpChallenge>(e =>
        {
            e.ToTable("OtpChallenges");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Purpose).HasMaxLength(10).IsUnicode(false);
            e.Property(x => x.Channel).HasMaxLength(10).IsUnicode(false);
            e.Property(x => x.CodeHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
            e.Property(x => x.DesktopUser).HasMaxLength(50);
            e.Property(x => x.DesktopCompany).HasMaxLength(50).IsUnicode(false);
            e.HasIndex(x => x.UserId);
        });

        b.Entity<AdminPasswordResetRequest>(e =>
        {
            e.ToTable("AdminPasswordResetRequests");
            e.HasKey(x => x.Id);
            e.Property(x => x.UserName).HasMaxLength(50);
            e.Property(x => x.RequestDate).HasColumnType("datetime2(3)").HasDefaultValueSql("SYSUTCDATETIME()");
            e.HasIndex(x => x.SessionId).IsUnique();
        });
    }

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();
    public DbSet<AdminPasswordResetRequest> AdminPasswordResetRequests => Set<AdminPasswordResetRequest>();
    public DbSet<ActivityLogEntry> ActivityLog => Set<ActivityLogEntry>();
}
