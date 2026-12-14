using System.Security.Cryptography;
using System.Text;
using BCSHRS.Data;
using BCSHRS.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BCSHRS.Services.New;

public record TokenPair(string AccessToken, DateTime AccessExpiresUtc, string RefreshToken, DateTime RefreshExpiresUtc);

/// <summary>
/// Access token = JWT (claims: sub, name, userType, companyCode, domain, companyProfileId, employeeId, role). Refresh token = random opaque string, stored
/// only as a SHA-256, rotated on every use; using an old (already rotated) token revokes the whole login family. Replaces the legacy
/// 20-minute session + AuthToken cookie (lifetimes: access 20, refresh 40 minutes).
/// Two kinds of login share this: a member (userType "member", AspNetUsers) and an admin (userType "desktop", HRPack TT_USERS; sub = "desktop:" + name).
/// </summary>
public class TokenService
{
    public const string InvalidRefresh = "Invalid or expired session. Please login again.";
    public const string Member = "member";
    public const string Desktop = "desktop";

    private readonly IdpDbContext _ctx;
    private readonly IdentityUserManager _users;
    private readonly LegacySql _sql;
    private readonly JwtOptions _jwt;
    private readonly TimeProvider _time;
    private readonly DesktopSessionService _desktop;
    private readonly IActivityLog _activity;

    public TokenService(IdpDbContext ctx, IdentityUserManager users, LegacySql sql, IOptions<JwtOptions> jwt, TimeProvider time, DesktopSessionService desktop, IActivityLog activity)
    { _ctx = ctx; _users = users; _sql = sql; _jwt = jwt.Value; _time = time; _desktop = desktop; _activity = activity; }

    private DateTime UtcNow => _time.GetUtcNow().UtcDateTime;
    private static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    private static string NewToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static SymmetricSecurityKey SigningKey(JwtOptions o)
    {
        var bytes = Encoding.UTF8.GetBytes(o.Key);
        if (bytes.Length < 32) throw new InvalidOperationException("Jwt:Key must be at least 32 bytes (set it with user-secrets or the Jwt__Key environment variable).");
        return new SymmetricSecurityKey(bytes);
    }

    // ---- issuing --------------------------------------------------------------------------------------------------------------------------
    public async Task<TokenPair> IssueAsync(AppUser user, string? ip, CancellationToken ct = default) => (await IssueMemberAsync(user, ip, null, ct)).Pair;

    public async Task<TokenPair> IssueDesktopAsync(DesktopPrincipal p, string? ip, CancellationToken ct = default) => (await IssueDesktopCoreAsync(p, ip, null, ct)).Pair;

    private async Task<(TokenPair Pair, Guid RefreshId)> IssueMemberAsync(AppUser user, string? ip, Guid? familyId, CancellationToken ct)
    {
        var roles = await _users.GetRolesAsync(user);
        var company = string.IsNullOrEmpty(user.CompanyId) ? null : await _sql.GetCompanyAsync(user.CompanyId, ct);

        var claims = new Dictionary<string, object>
        {
            ["sub"] = user.Id.ToString(),
            ["name"] = user.UserName ?? "",
            ["jti"] = Guid.NewGuid().ToString("N"),
            ["userType"] = Member,
            ["role"] = roles.ToArray()
        };
        if (!string.IsNullOrEmpty(user.CompanyId)) claims["companyCode"] = user.CompanyId;
        if (!string.IsNullOrEmpty(user.EmployeeId)) claims["employeeId"] = user.EmployeeId;
        if (company is not null) { claims["domain"] = company.Value.Domain; claims["companyProfileId"] = company.Value.Id.ToString(); }

        return await StoreAsync(claims, new RefreshToken { UserId = user.Id }, ip, familyId, ct);
    }

    private async Task<(TokenPair Pair, Guid RefreshId)> IssueDesktopCoreAsync(DesktopPrincipal p, string? ip, Guid? familyId, CancellationToken ct)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = $"desktop:{p.UserName}",
            ["name"] = p.UserName,
            ["jti"] = Guid.NewGuid().ToString("N"),
            ["userType"] = Desktop,
            ["role"] = new[] { p.RoleName },
            ["companyCode"] = p.CompanyCode,
            ["domain"] = p.Domain,
            ["companyProfileId"] = p.CompanyProfileId.ToString()
        };
        if (!string.IsNullOrEmpty(p.EmployeeCode)) claims["employeeId"] = p.EmployeeCode;

        return await StoreAsync(claims, new RefreshToken { DesktopUser = p.UserName, DesktopCompany = p.CompanyCode }, ip, familyId, ct);
    }

    private async Task<(TokenPair Pair, Guid RefreshId)> StoreAsync(Dictionary<string, object> claims, RefreshToken subject, string? ip, Guid? familyId, CancellationToken ct)
    {
        var now = UtcNow;
        var accessExpires = now.AddMinutes(_jwt.AccessTokenMinutes);
        var access = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer, Audience = _jwt.Audience, Claims = claims,
            NotBefore = now, IssuedAt = now, Expires = accessExpires,
            SigningCredentials = new SigningCredentials(SigningKey(_jwt), SecurityAlgorithms.HmacSha256)
        });

        var refresh = NewToken();
        var refreshExpires = now.AddMinutes(_jwt.RefreshTokenMinutes);
        subject.FamilyId = familyId ?? Guid.NewGuid();
        subject.TokenHash = Sha256(refresh);
        subject.CreatedAt = now;
        subject.ExpiresAt = refreshExpires;
        subject.CreatedByIp = ip;
        _ctx.RefreshTokens.Add(subject);
        await _ctx.SaveChangesAsync(ct);
        return (new TokenPair(access, accessExpires, refresh, refreshExpires), subject.Id);
    }

    // ---- rotation -------------------------------------------------------------------------------------------------------------------------
    /// <summary>The unused, unexpired refresh token row of the wanted kind (member / desktop). A rotated or revoked token that is presented again revokes its family.</summary>
    private async Task<RefreshToken?> TakeAsync(string refreshToken, bool desktop, CancellationToken ct)
    {
        var hash = Sha256(refreshToken);
        var old = await _ctx.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (old is null || (old.DesktopUser != null) != desktop) return null;

        if (old.RevokedAt != null)                                   // a rotated/revoked token is presented again: assume it was stolen
        {
            await RevokeFamilyAsync(old.FamilyId, ct);
            // audit log (L3): only a token that was ROTATED (replaced by a newer one) is a theft sign; one revoked by a logout is just an old tab
            if (old.ReplacedById != null)
            {
                var (name, type, company) = await OwnerAsync(old);
                _activity.Write(new ActivityEvent(ActivityCategory.Security, "RefreshTokenReuse", ActivityOutcome.Denied, "Session", old.FamilyId.ToString(),
                    "An already used refresh token was presented again (possible theft): every session of this sign-in was ended.", name, type, company));
            }
            return null;
        }
        if (old.ExpiresAt <= UtcNow) return null;
        return old;
    }

    private async Task<bool> RevokeOneAsync(Guid id, CancellationToken ct) =>
        await _ctx.RefreshTokens.Where(t => t.Id == id && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, UtcNow), ct) == 1;   // two parallel refreshes: only one wins

    /// <summary>Rotates a member's refresh token. Null when it is unknown, expired, already used or the account is no longer allowed to log in.</summary>
    public async Task<(TokenPair? Pair, AppUser? User)> RefreshAsync(string refreshToken, string? ip, CancellationToken ct = default)
    {
        var old = await TakeAsync(refreshToken, desktop: false, ct);
        if (old is null) return (null, null);

        var user = await _users.FindByIdAsync(old.UserId.ToString()!);
        if (user is null || !user.IsApproved || (user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow))
        { await RevokeFamilyAsync(old.FamilyId, ct); return (null, null); }

        if (!await RevokeOneAsync(old.Id, ct)) return (null, null);

        _ctx.ChangeTracker.Clear();
        var (pair, newId) = await IssueMemberAsync(user, ip, old.FamilyId, ct);
        await _ctx.RefreshTokens.Where(t => t.Id == old.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.ReplacedById, (Guid?)newId), ct);
        return (pair, user);
    }

    /// <summary>Rotates an admin's refresh token. The TT_USERS row must still exist, not be locked out, and the user must still have a role for the company.</summary>
    public async Task<(TokenPair? Pair, DesktopPrincipal? Principal)> RefreshDesktopAsync(string refreshToken, string? ip, CancellationToken ct = default)
    {
        var old = await TakeAsync(refreshToken, desktop: true, ct);
        if (old is null) return (null, null);

        var principal = await _desktop.ResolveAsync(old.DesktopUser!, old.DesktopCompany ?? "", ct);
        if (principal is null) { await RevokeFamilyAsync(old.FamilyId, ct); return (null, null); }

        if (!await RevokeOneAsync(old.Id, ct)) return (null, null);

        _ctx.ChangeTracker.Clear();
        var (pair, newId) = await IssueDesktopCoreAsync(principal, ip, old.FamilyId, ct);
        await _ctx.RefreshTokens.Where(t => t.Id == old.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.ReplacedById, (Guid?)newId), ct);
        return (pair, principal);
    }

    // ---- revoking -------------------------------------------------------------------------------------------------------------------------
    public async Task RevokeFamilyAsync(Guid familyId, CancellationToken ct = default) =>
        await _ctx.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, UtcNow), ct);

    /// <summary>Logout: ends the sign-in (the whole token family). Returns who was signed in (for the audit log), or null for an unknown token.</summary>
    public async Task<(string? UserName, string UserType, string? CompanyCode)?> RevokeAsync(string refreshToken, CancellationToken ct = default)
    {
        var hash = Sha256(refreshToken);
        var t = await _ctx.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (t is null) return null;
        await RevokeFamilyAsync(t.FamilyId, ct);
        return await OwnerAsync(t);
    }

    /// <summary>Who a refresh token belongs to: the admin (TT_USERS name + company) or the member (user name + company).</summary>
    private async Task<(string? UserName, string UserType, string? CompanyCode)> OwnerAsync(RefreshToken t)
    {
        if (t.DesktopUser != null) return (t.DesktopUser, Desktop, t.DesktopCompany);
        var user = t.UserId is { } id ? await _users.FindByIdAsync(id.ToString()) : null;
        return (user?.UserName, Member, user?.CompanyId);
    }

    /// <summary>Every login of an admin (all companies): after a password change nobody stays logged in with the old password.</summary>
    public async Task RevokeAllDesktopAsync(string desktopUser, CancellationToken ct = default) =>
        await _ctx.RefreshTokens.Where(t => t.DesktopUser == desktopUser && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, UtcNow), ct);

    public async Task RevokeAllAsync(Guid userId, CancellationToken ct = default) =>
        await _ctx.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, UtcNow), ct);
}
