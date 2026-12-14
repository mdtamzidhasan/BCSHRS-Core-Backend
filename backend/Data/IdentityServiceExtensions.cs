using BCSHRS.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BCSHRS.Data;

public static class IdentityServiceExtensions
{
    /// <summary>
    /// Registers EF Core (BCSHRS_idp) and ASP.NET Core Identity with Guid keys.
    /// Options follow the legacy Membership settings (Web.config: minRequiredPasswordLength=8, no non-alphanumeric requirement,
    /// maxInvalidPasswordAttempts=5, locked users stay locked until an admin unlocks them).
    /// </summary>
    public static IServiceCollection AddIdpIdentity(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<IdpDbContext>(o => o.UseSqlServer(connectionString));

        services.AddDataProtection();   // needed by the Identity token providers (reset / verification tokens)

        services
            .AddIdentityCore<AppUser>(o =>
            {
                // 2,153 legacy user names contain spaces; the default character set would reject them on create/update
                o.User.AllowedUserNameCharacters = "";
                o.User.RequireUniqueEmail = false;               // some legacy accounts have no e-mail

                o.Password.RequiredLength = 8;                   // legacy minRequiredPasswordLength
                o.Password.RequireNonAlphanumeric = false;       // legacy minRequiredNonalphanumericCharacters = 0
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;

                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;           // legacy maxInvalidPasswordAttempts
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromDays(365 * 100);   // legacy: no automatic unlock
            })
            .AddRoles<AppRole>()
            .AddUserManager<LegacyAwareUserManager>()      // understands the legacy Membership passwords (lazy migration)
            .AddEntityFrameworkStores<IdpDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        // TODO (not done yet): login endpoint + JWT, IsApproved check, 90-day expiry, permission policy.
        return services;
    }
}
