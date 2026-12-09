using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BCSHRS.Data;

namespace BCSHRS.Security;

/// <summary>
/// Verification of the passwords stored by the legacy ASP.NET Membership (aspnet_Membership.Password / PasswordSalt).
///
/// Legacy algorithm (CustomMembershipProvider.CheckPassword / EncryptPassword, PasswordFormat = Hashed):
///     hash = Base64( SHA1( Base64Decode(salt) + UTF16LE(input) ) )
/// where input is NOT the typed password but HtmlEncode(checkScript(password)): that is what the legacy login page
/// (Default.aspx.cs:169) handed to Membership.ValidateUser, and the stored hashes were produced from that string.
///
/// Verified against the original .NET Framework code (System.Web.HttpUtility.HtmlEncode) and the Laravel reference
/// (app/Services/LegacyPasswordHasher.php, app/Support/LegacyInput.php) on 36 test vectors.
/// </summary>
public static class LegacyPassword
{
    // Legacy: @"</?(?i:script|embed|object|frameset|frame|iframe|meta|link|style)(.|\n|\s)*?>", Singleline | IgnoreCase.
    // (.|\n|\s)*? is the same as .*? under Singleline; the simpler form avoids catastrophic backtracking.
    private static readonly Regex DangerousTags = new(
        @"</?(?:script|embed|object|frameset|frame|iframe|meta|link|style).*?>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));

    /// <summary>Legacy checkScript(): removes script/embed/object/frame/iframe/meta/link/style tags.</summary>
    public static string CheckScript(string input) => DangerousTags.Replace(input, string.Empty);

    /// <summary>
    /// .NET Framework 4.x HttpUtility.HtmlEncode: escapes &lt; &gt; " &amp; ' and writes every character in U+00A0..U+00FF as a
    /// decimal entity (&amp;#233;). Everything else is unchanged.
    /// </summary>
    public static string HtmlEncode(string input)
    {
        var sb = new StringBuilder(input.Length + 16);
        foreach (var ch in input)
        {
            switch (ch)
            {
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '&': sb.Append("&amp;"); break;
                case '\'': sb.Append("&#39;"); break;
                default:
                    if (ch >= ' ' && ch <= 'ÿ') sb.Append("&#").Append((int)ch).Append(';');
                    else sb.Append(ch);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>The exact string the legacy code hashed for a typed password.</summary>
    public static string Normalize(string password) => HtmlEncode(CheckScript(password));

    /// <summary>Legacy hash of a typed password (login): the hash of Normalize(password).</summary>
    public static string Hash(string password, string saltBase64) => HashRaw(Normalize(password), saltBase64);

    /// <summary>
    /// Legacy EncryptPassword(pass, Hashed, salt, SHA1) of the string exactly as given. The legacy change-password code hashed the new password
    /// without checkScript (login uses Normalize), so history checks need this form too.
    /// </summary>
#pragma warning disable CA5350 // SHA1 is the legacy Membership format; it is only used to recognise old passwords
    public static string HashRaw(string text, string saltBase64)
    {
        var salt = Convert.FromBase64String(saltBase64);
        var pw = Encoding.Unicode.GetBytes(text);                  // UTF-16LE
        var all = new byte[salt.Length + pw.Length];
        Buffer.BlockCopy(salt, 0, all, 0, salt.Length);
        Buffer.BlockCopy(pw, 0, all, salt.Length, pw.Length);
        return Convert.ToBase64String(SHA1.HashData(all));
    }
#pragma warning restore CA5350

    /// <summary>Verifies a typed password against the legacy credential of the user (SHA1 + salt).</summary>
    public static bool Verify(AppUser user, string password)
    {
        var stored = user.LegacyPasswordHash;
        if (string.IsNullOrEmpty(stored)) return false;

        try
        {
            if (string.IsNullOrEmpty(user.LegacySalt)) return false;
            var computed = Hash(password, user.LegacySalt);
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(computed), Encoding.ASCII.GetBytes(stored));
        }
        catch (Exception ex) when (ex is FormatException or RegexMatchTimeoutException or ArgumentException)
        {
            return false;   // malformed salt / hash / pathological input: never a successful login
        }
    }
}
