using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace BCSHRS.Services.Utility;

public record MathCaptchaChallenge(Guid ChallengeId, string Question);

/// <summary>Registration math challenge; the answer is held server-side and consumed on the first verification attempt.</summary>
public class MathCaptchaService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private readonly IMemoryCache _cache;

    public MathCaptchaService(IMemoryCache cache) => _cache = cache;

    public MathCaptchaChallenge Create()
    {
        // 10..49 + 10..49: 79 possible answers (was 1..20: 39, a blind guess of 21 was right 5% of the time). The sum stays below 100, so the answer box (3 characters) is unchanged.
        var left = RandomNumberGenerator.GetInt32(10, 50);
        var right = RandomNumberGenerator.GetInt32(10, 50);
        var id = Guid.NewGuid();

        _cache.Set(CacheKey(id), left + right, Lifetime);
        return new MathCaptchaChallenge(id, $"{left} + {right} = ?");
    }

    public bool Verify(Guid challengeId, string? answer)
    {
        var key = CacheKey(challengeId);
        if (!_cache.TryGetValue<int>(key, out var expected))
            return false;

        _cache.Remove(key);
        return int.TryParse(answer, out var actual) && actual == expected;
    }

    private static string CacheKey(Guid id) => $"registration-captcha:{id:N}";
}
