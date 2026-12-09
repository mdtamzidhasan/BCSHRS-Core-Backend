using System.Security.Cryptography;
using System.Text;

namespace BCSHRS.Security;

/// <summary>
/// The two CryptKci COM calls (clsCryptoAPI, CryptKci.dll) the legacy admin (desktop user, HRPack TT_USERS) login depends on. Both were derived by
/// calling the real COM component and matching its output byte for byte (the vectors are in the unit tests):
///   CreateHash(text, 1, true, false, true)  = upper-case hex MD5 of the Windows-1252 bytes of the text.
///   Decrypt(2, 1), EnhancedProvider = false = CryptoAPI base-provider RC4 with a 40-bit key: the first 5 bytes of MD4(password) + 11 zero bytes.
/// Legacy: DesktopProvider.ValidateDesktopUser / DecryptData.
/// </summary>
public static class CryptKci
{
    private const string DesktopPepper = "AQALTAXTOOLFUSION";     // static pepper of DesktopProvider.ValidateDesktopUser

    private static readonly Encoding Ansi = CreateAnsi();

    private static Encoding CreateAnsi()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    }

    public static string CreateHash(string text) => Convert.ToHexString(MD5.HashData(Ansi.GetBytes(text)));

    /// <summary>TT_USERS.passw = CreateHash( CreateHash(password) + "AQALTAXTOOLFUSION" + TT_USERS.S ).</summary>
    public static string DesktopPasswordHash(string password, string salt) => CreateHash(CreateHash(password) + DesktopPepper + salt);

    /// <summary>Legacy: <c>checkedPassword == lUser.Password</c> — exact, case-sensitive.</summary>
    public static bool VerifyDesktopPassword(string password, string salt, string storedHash)
    {
        var a = Encoding.UTF8.GetBytes(DesktopPasswordHash(password, salt));
        var b = Encoding.UTF8.GetBytes(storedHash ?? "");
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>DesktopProvider.DecryptData(hex, key): hex -> bytes -> RC4 -> ANSI text. "" when the input is not valid hex (the legacy Decrypt() returns false).</summary>
    public static string DecryptHex(string? hexData, string key)
    {
        if (string.IsNullOrEmpty(hexData) || hexData.Length % 2 != 0 || !hexData.All(Uri.IsHexDigit)) return "";
        var rc4Key = new byte[16];
        Array.Copy(Md4(Ansi.GetBytes(key)), rc4Key, 5);
        return Ansi.GetString(Rc4(rc4Key, Convert.FromHexString(hexData)));
    }

    private static byte[] Rc4(byte[] key, byte[] data)
    {
        var s = new byte[256];
        for (var i = 0; i < 256; i++) s[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
        }
        var output = new byte[data.Length];
        int a = 0, b = 0;
        for (var n = 0; n < data.Length; n++)
        {
            a = (a + 1) & 255;
            b = (b + s[a]) & 255;
            (s[a], s[b]) = (s[b], s[a]);
            output[n] = (byte)(data[n] ^ s[(s[a] + s[b]) & 255]);
        }
        return output;
    }

    // MD4 (RFC 1320) — .NET has no built-in MD4; CryptoAPI derives the RC4 key from it.
    public static byte[] Md4(byte[] message)
    {
        var padded = new List<byte>(message) { 0x80 };
        while (padded.Count % 64 != 56) padded.Add(0);
        padded.AddRange(BitConverter.GetBytes((ulong)message.Length * 8));

        uint a0 = 0x67452301, b0 = 0xefcdab89, c0 = 0x98badcfe, d0 = 0x10325476;
        var x = new uint[16];
        var block = padded.ToArray();
        for (var off = 0; off < block.Length; off += 64)
        {
            for (var i = 0; i < 16; i++) x[i] = BitConverter.ToUInt32(block, off + i * 4);
            uint a = a0, b = b0, c = c0, d = d0;

            static uint Rol(uint v, int s) => (v << s) | (v >> (32 - s));
            static uint F(uint x, uint y, uint z) => (x & y) | (~x & z);
            static uint G(uint x, uint y, uint z) => (x & y) | (x & z) | (y & z);
            static uint H(uint x, uint y, uint z) => x ^ y ^ z;

            var s1 = new[] { 3, 7, 11, 19 };
            for (var i = 0; i < 16; i++)
            {
                var t = Rol(a + F(b, c, d) + x[i], s1[i % 4]);
                (a, b, c, d) = (d, t, b, c);
            }
            var s2 = new[] { 3, 5, 9, 13 };
            var k2 = new[] { 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15 };
            for (var i = 0; i < 16; i++)
            {
                var t = Rol(a + G(b, c, d) + x[k2[i]] + 0x5a827999, s2[i % 4]);
                (a, b, c, d) = (d, t, b, c);
            }
            var s3 = new[] { 3, 9, 11, 15 };
            var k3 = new[] { 0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15 };
            for (var i = 0; i < 16; i++)
            {
                var t = Rol(a + H(b, c, d) + x[k3[i]] + 0x6ed9eba1, s3[i % 4]);
                (a, b, c, d) = (d, t, b, c);
            }
            a0 += a; b0 += b; c0 += c; d0 += d;
        }
        var result = new byte[16];
        BitConverter.GetBytes(a0).CopyTo(result, 0);
        BitConverter.GetBytes(b0).CopyTo(result, 4);
        BitConverter.GetBytes(c0).CopyTo(result, 8);
        BitConverter.GetBytes(d0).CopyTo(result, 12);
        return result;
    }
}
