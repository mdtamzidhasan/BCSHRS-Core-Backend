using BCSHRS.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BCSHRS.Security;

/// <summary>
/// UserManager that understands the legacy Membership passwords (lazy migration).
///
/// Identity skips the password hasher completely when AspNetUsers.PasswordHash is NULL (it returns "failed" first), so the legacy
/// credential cannot be handled inside an IPasswordHasher. This class hooks in where Identity does the check:
///   * PasswordHash present  -> normal Identity verification (PBKDF2), unchanged
///   * PasswordHash NULL and a legacy credential exists -> verify it (LegacyPassword). On success it returns SuccessRehashNeeded, so
///     UserManager.CheckPasswordAsync stores a NEW Identity hash for the typed password (password rules are not applied to it) and
///     saves the user; the legacy columns are cleared on that same save. From then on the legacy hash is gone.
///   * nothing stored (the 81 accounts that never had a password) -> failed
/// Wrong passwords change nothing (lockout counting is done by SignInManager as usual).
/// </summary>
public class LegacyAwareUserManager : UserManager<AppUser>
{
    public LegacyAwareUserManager(
        IUserStore<AppUser> store,
        IOptions<IdentityOptions> optionsAccessor,
        IPasswordHasher<AppUser> passwordHasher,
        IEnumerable<IUserValidator<AppUser>> userValidators,
        IEnumerable<IPasswordValidator<AppUser>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<AppUser>> logger)
        : base(store, optionsAccessor, passwordHasher, userValidators, passwordValidators, keyNormalizer, errors, services, logger)
    {
    }

    protected override async Task<PasswordVerificationResult> VerifyPasswordAsync(
        IUserPasswordStore<AppUser> store, AppUser user, string password)
    {
        var current = await store.GetPasswordHashAsync(user, CancellationToken);
        if (current is not null)
            return await base.VerifyPasswordAsync(store, user, password);

        if (!LegacyPassword.Verify(user, password))
            return PasswordVerificationResult.Failed;

        // correct legacy password: Identity will now hash it with PBKDF2 and save the user; clear the legacy credential in the same save
        user.LegacyPasswordHash = null;
        user.LegacySalt = null;
        user.LegacyPasswordFormat = null;
        return PasswordVerificationResult.SuccessRehashNeeded;
    }
}
