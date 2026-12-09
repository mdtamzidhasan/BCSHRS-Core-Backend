using BCSHRS.Data;

namespace BCSHRS.Security;

/// <summary>
/// The legacy lock counter, aspnet_Membership_UpdateUserInfo (called with MaxInvalidPasswordAttempts = 5, PasswordAttemptWindow = 20):
///   wrong password: if now &gt; windowStart + window  -> count = 1, else count + 1; windowStart = now (sliding);
///                   count &gt;= max -> locked ("IsLockedOut"), LastLockoutDate = now. A locked account is not touched any more.
///   right password: if count &gt; 0 -> count = 0, windowStart = none, LastLockoutDate = none; LastLoginDate = now.
/// Local server time (GETDATE()) is used for all these columns, as in the legacy procedure.
/// A lock is stored as LockoutEnd = DateTimeOffset.MaxValue: legacy locks never expire, an admin has to unlock.
/// </summary>
public static class LockoutPolicy
{
    private static readonly DateTime NoWindow = new(1754, 1, 1);

    public static bool IsLocked(AppUser user) => user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;

    public static void RegisterFailure(AppUser user, DateTime now, int maxAttempts, int windowMinutes)
    {
        if (IsLocked(user)) return;
        var start = user.FailedPasswordAttemptWindowStart ?? NoWindow;
        user.AccessFailedCount = now > start.AddMinutes(windowMinutes) ? 1 : user.AccessFailedCount + 1;
        user.FailedPasswordAttemptWindowStart = now;
        if (user.AccessFailedCount >= maxAttempts)
        {
            user.LockoutEnd = DateTimeOffset.MaxValue;
            user.LastLockoutDate = now;
        }
    }

    public static void RegisterSuccess(AppUser user, DateTime now)
    {
        if (user.AccessFailedCount > 0)
        {
            user.AccessFailedCount = 0;
            user.FailedPasswordAttemptWindowStart = null;
            user.LastLockoutDate = null;
        }
        user.LastLoginDate = now;
        user.LastActivityDate = now;              // UpdateUserInfo with UpdateLastLoginActivityDate sets both
    }
}
