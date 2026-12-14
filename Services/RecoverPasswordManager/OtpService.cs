using System.Security.Cryptography;
using System.Text;
using BCSHRS.Data;
using BCSHRS.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BCSHRS.Services.RecoverPasswordManager;

public record OpResult(bool Ok, string? Error = null);

/// <summary>
/// One-time codes (legacy: VerifyUser.aspx.cs / ResetPassword.aspx.cs + RecoverPasswordManager).
/// Kept from the legacy: 6-digit numeric code, sent by e-mail or SMS, compared exactly after Trim(), valid for the 20-minute session.
/// Different on purpose (agreed): cryptographic random number, the code is stored only as an HMAC, at most 5 wrong attempts, at most 3 sends per challenge.
/// </summary>
public class OtpService
{
    public const string Login = "login";
    public const string Forgot = "forgot";
    public const string Admin = "admin";
    public const string AdminForgot = "adminreset";           // forgot-password wizard of an admin (column is varchar(10))
    public const string ExpiredMessage = "Time expired. Please try again";                  // legacy: "Time expired.Please try again"
    public const string WrongCodeMessage = "Provide correct verification code.";           // legacy
    public const string TooManyWrongMessage = "Too many wrong codes. Please start again.";
    public const string TooManySendsMessage = "Too many codes have been requested. Please start again.";
    public const string NoCodeMessage = "Please request a verification code first.";
    public const string TooManyForAccountMessage = "Too many verification codes have been requested for this account. Please wait an hour and try again.";

    private readonly IdpDbContext _ctx;
    private readonly OtpOptions _opt;
    private readonly byte[] _key;
    private readonly TimeProvider _time;

    public OtpService(IdpDbContext ctx, IOptions<OtpOptions> opt, IOptions<JwtOptions> jwt, TimeProvider time)
    {
        _ctx = ctx; _opt = opt.Value; _time = time;
        _key = Encoding.UTF8.GetBytes(jwt.Value.Key);      // HMAC key for the stored code hashes (same secret store as the JWT key)
    }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    private string HashCode(Guid challengeId, string code) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"otp:{challengeId:N}:{code}"))).ToLowerInvariant();

    public async Task<Guid> CreateChallengeAsync(Guid userId, string purpose, CancellationToken ct = default)
    {
        var now = UtcNow;
        var ch = new OtpChallenge { Id = Guid.NewGuid(), UserId = userId, Purpose = purpose, CreatedAt = now, ExpiresAt = now.AddMinutes(_opt.TtlMinutes) };
        _ctx.OtpChallenges.Add(ch);
        await _ctx.SaveChangesAsync(ct);
        return ch.Id;
    }

    /// <summary>A challenge of the admin (desktop user, HRPack TT_USERS) login: the subject is the TT_USERS name and the company of the login.</summary>
    public async Task<Guid> CreateDesktopChallengeAsync(string desktopUser, string? companyCode, CancellationToken ct = default, string purpose = Admin)
    {
        var now = UtcNow;
        var ch = new OtpChallenge { Id = Guid.NewGuid(), DesktopUser = desktopUser, DesktopCompany = companyCode, Purpose = purpose, CreatedAt = now, ExpiresAt = now.AddMinutes(_opt.TtlMinutes) };
        _ctx.OtpChallenges.Add(ch);
        await _ctx.SaveChangesAsync(ct);
        return ch.Id;
    }

    /// <summary>The challenge if it exists for this purpose, is not used up and not expired.</summary>
    public async Task<OtpChallenge?> GetActiveAsync(Guid id, string purpose, CancellationToken ct = default)
    {
        var ch = await _ctx.OtpChallenges.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.Purpose == purpose, ct);
        return ch is null || ch.ConsumedAt != null || ch.ExpiresAt <= UtcNow ? null : ch;
    }

    /// <summary>
    /// Generates a code, stores its hash and returns it for sending. Code null = not sent, Error says why: the challenge's own limit (MaxSends) or the account's limit per hour over all its challenges
    /// (MaxSendsPerAccountPerHour; counted from the database, so it holds over a restart and does not depend on the caller's IP: an office behind one IP is not affected).
    /// </summary>
    public async Task<(string? Code, string? Error)> PrepareCodeAsync(Guid id, string channel, CancellationToken ct = default)
    {
        var now = UtcNow;
        if (_opt.MaxSendsPerAccountPerHour > 0)
        {
            var subject = await _ctx.OtpChallenges.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.UserId, c.DesktopUser, c.DesktopCompany }).SingleOrDefaultAsync(ct);
            if (subject is not null)
            {
                var since = now.AddHours(-1);
                var mine = _ctx.OtpChallenges.Where(c => c.CreatedAt >= since);
                mine = subject.UserId is { } user ? mine.Where(c => c.UserId == user) : mine.Where(c => c.UserId == null && c.DesktopUser == subject.DesktopUser && c.DesktopCompany == subject.DesktopCompany);
                if (await mine.SumAsync(c => c.SendCount, ct) >= _opt.MaxSendsPerAccountPerHour) return (null, TooManyForAccountMessage);
            }
        }

        var code = RandomNumberGenerator.GetInt32((int)Math.Pow(10, _opt.CodeLength - 1), (int)Math.Pow(10, _opt.CodeLength)).ToString();
        var hash = HashCode(id, code);
        var rows = await _ctx.OtpChallenges
            .Where(c => c.Id == id && c.ConsumedAt == null && c.SendCount < _opt.MaxSends && c.FailedAttempts < _opt.MaxAttempts)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.CodeHash, hash)
                .SetProperty(c => c.Channel, channel)
                .SetProperty(c => c.SendCount, c => c.SendCount + 1)
                .SetProperty(c => c.ExpiresAt, now.AddMinutes(_opt.TtlMinutes)), ct);
        return rows == 1 ? (code, null) : (null, TooManySendsMessage);
    }

    /// <summary>Checks a typed code. Returns the user id of the challenge when it is right; the challenge is then used up.</summary>
    /// <summary>The challenge as it is (any purpose, used or not, expired or not), read only: for the audit log, to name the user of a failed OTP step.</summary>
    public Task<OtpChallenge?> PeekAsync(Guid id, CancellationToken ct = default) =>
        _ctx.OtpChallenges.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);

    public async Task<(OpResult Result, Guid UserId)> VerifyAsync(Guid id, string purpose, string? typedCode, CancellationToken ct = default)
    {
        var (res, ch) = await VerifyChallengeAsync(id, purpose, typedCode, ct);
        return (res, ch?.UserId ?? default);
    }

    /// <summary>Same check; returns the whole challenge (the admin login needs the desktop user and company stored in it).</summary>
    public async Task<(OpResult Result, OtpChallenge? Challenge)> VerifyChallengeAsync(Guid id, string purpose, string? typedCode, CancellationToken ct = default)
    {
        var now = UtcNow;
        var ch = await _ctx.OtpChallenges.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.Purpose == purpose, ct);
        if (ch is null || ch.ConsumedAt != null || ch.ExpiresAt <= now) return (new OpResult(false, ExpiredMessage), null);
        if (ch.FailedAttempts >= _opt.MaxAttempts) return (new OpResult(false, TooManyWrongMessage), null);
        if (ch.CodeHash is null) return (new OpResult(false, NoCodeMessage), null);

        // every try takes one attempt FIRST, in one UPDATE (OWASP-AUDIT F1): parallel requests cannot all pass the "5 attempts" check with the same old count. Same rule as before: 5 tries, the 5th may be right.
        var claimed = await _ctx.OtpChallenges.Where(c => c.Id == id && c.ConsumedAt == null && c.FailedAttempts < _opt.MaxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1), ct);
        if (claimed == 0) return (new OpResult(false, TooManyWrongMessage), null);

        var code = (typedCode ?? "").Trim();
        var ok = code.Length > 0 && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HashCode(id, code)), Encoding.ASCII.GetBytes(ch.CodeHash));
        if (!ok) return (new OpResult(false, WrongCodeMessage), null);

        var rows = await _ctx.OtpChallenges.Where(c => c.Id == id && c.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, now).SetProperty(c => c.FailedAttempts, c => c.FailedAttempts - 1), ct);   // one use, even with two parallel requests; the right try is not a failure
        return rows == 1 ? (new OpResult(true), ch) : (new OpResult(false, ExpiredMessage), null);
    }
}
