using System.Security.Cryptography;
using System.Text;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Storage;

namespace BCSHRS.Services.CustomMembershipProvider;

/// <summary>
/// Changing and resetting a password with the legacy rules (CustomMembershipProvider.ChangePassword + the page rules):
///   page rule (8+, digit, lower, upper, one of @#$%^+=)  ->  new != old  ->  new != user name  ->  never used before (ALL earlier passwords in PasswordLog).
/// On success: the new password is stored as an ASP.NET Core Identity hash, the legacy credential is cleared, LastPasswordChangedDate = now (restarts the
/// 90-day clock), the hash is added to PasswordLog and all refresh tokens of the user are revoked. All in one transaction.
/// </summary>
public class PasswordService
{
    public const string ConfirmMismatch = "The Confirm New Password entry must match the New Password entry.";
    public const string WrongCurrent = "Current password is incorrect.";

    private readonly IdpDbContext _ctx;
    private readonly IdentityUserManager _users;
    private readonly IPasswordHasher<AppUser> _hasher;
    private readonly LegacySql _sql;
    private readonly TokenService _tokens;
    private readonly TimeProvider _time;

    public PasswordService(IdpDbContext ctx, IdentityUserManager users, IPasswordHasher<AppUser> hasher, LegacySql sql, TokenService tokens, TimeProvider time)
    { _ctx = ctx; _users = users; _hasher = hasher; _sql = sql; _tokens = tokens; _time = time; }

    /// <summary>
    /// True when the new password equals one used before. Old rows have a salt (legacy SHA1: compared in the forms the legacy pages hashed — as typed,
    /// HtmlEncode'd, and checkScript+HtmlEncode'd); newer rows hold an Identity hash.
    /// </summary>
    public async Task<bool> IsRepeatedAsync(AppUser user, string newPassword, CancellationToken ct = default)
    {
        var forms = new[] { newPassword, LegacyPassword.HtmlEncode(newPassword), LegacyPassword.Normalize(newPassword) }.Distinct().ToArray();
        foreach (var row in await _sql.GetPasswordLogsAsync(user.Id, ct))
        {
            if (string.IsNullOrEmpty(row.Password)) continue;
            if (!string.IsNullOrEmpty(row.Salt))
            {
                foreach (var f in forms)
                {
                    try
                    {
                        if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(LegacyPassword.HashRaw(f, row.Salt)), Encoding.ASCII.GetBytes(row.Password))) return true;
                    }
                    catch (FormatException) { /* malformed legacy salt: cannot match */ }
                }
            }
            else if (_hasher.VerifyHashedPassword(user, row.Password, newPassword) != PasswordVerificationResult.Failed) return true;
        }
        return false;
    }

    private async Task<OpResult> CheckRulesAsync(AppUser user, string newPassword, string? current, string ruleMessage, CancellationToken ct)
    {
        if (!PasswordRules.MeetsPageRule(newPassword)) return new OpResult(false, ruleMessage);
        if (current != null && current == newPassword) return new OpResult(false, PasswordRules.SameAsOld);
        if (user.UserName == newPassword) return new OpResult(false, PasswordRules.SameAsUserName);
        if (await IsRepeatedAsync(user, newPassword, ct)) return new OpResult(false, PasswordRules.Repeated);
        return new OpResult(true);
    }

    /// <summary>Uses the transaction of the caller if there is one (reset request + password change are one unit), otherwise starts its own.</summary>
    private async Task<(IDbContextTransaction Tx, bool Own)> BeginAsync(CancellationToken ct)
    {
        var current = _ctx.Database.CurrentTransaction;
        return current != null ? (current, false) : (await _ctx.Database.BeginTransactionAsync(ct), true);
    }

    private async Task FinishAsync(AppUser user, CancellationToken ct)
    {
        user.LegacyPasswordHash = null; user.LegacySalt = null; user.LegacyPasswordFormat = null;
        user.LastPasswordChangedDate = _time.GetLocalNow().DateTime;          // legacy: GETDATE() of the server
        var upd = await _users.UpdateAsync(user);
        if (!upd.Succeeded) throw new InvalidOperationException(string.Join("; ", upd.Errors.Select(e => e.Description)));
        await _sql.AddPasswordLogAsync(user.Id, user.PasswordHash!, null, ct);
        await _tokens.RevokeAllAsync(user.Id, ct);
    }

    /// <summary>A logged-in user changes the password. The current password is verified here (the legacy page checked it only in the browser).</summary>
    public async Task<OpResult> ChangeAsync(AppUser user, string current, string newPassword, string confirm, CancellationToken ct = default)
    {
        if (newPassword != confirm) return new OpResult(false, ConfirmMismatch);
        var rules = await CheckRulesAsync(user, newPassword, current, PasswordRules.ChangePageRuleMessage, ct);
        if (!rules.Ok) return rules;
        if (!await _users.CheckPasswordAsync(user, current)) return new OpResult(false, WrongCurrent);

        var (tx, own) = await BeginAsync(ct);
        try
        {
            var res = await _users.ChangePasswordAsync(user, current, newPassword);
            if (!res.Succeeded) return new OpResult(false, res.Errors.First().Description);
            await FinishAsync(user, ct);
            if (own) await tx.CommitAsync(ct);
            return new OpResult(true);
        }
        finally { if (own) await tx.DisposeAsync(); }
    }

    /// <summary>The password reset of the forgot-password / expired-password page (no current password; the lock state is not changed, as in the legacy).</summary>
    public async Task<OpResult> ResetAsync(AppUser user, string newPassword, string confirm, CancellationToken ct = default)
    {
        if (newPassword != confirm) return new OpResult(false, ConfirmMismatch);
        var rules = await CheckRulesAsync(user, newPassword, null, PasswordRules.ResetPageRuleMessage, ct);
        if (!rules.Ok) return rules;

        var (tx, own) = await BeginAsync(ct);
        try
        {
            var token = await _users.GeneratePasswordResetTokenAsync(user);
            var res = await _users.ResetPasswordAsync(user, token, newPassword);
            if (!res.Succeeded) return new OpResult(false, res.Errors.First().Description);
            await FinishAsync(user, ct);
            if (own) await tx.CommitAsync(ct);
            return new OpResult(true);
        }
        finally { if (own) await tx.DisposeAsync(); }
    }
}
