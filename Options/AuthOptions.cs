namespace BCSHRS.Options;

/// <summary>JWT access token + opaque refresh token. Lifetimes follow the legacy 20-minute session (access 20, refresh 40).</summary>
public class JwtOptions
{
    public string Issuer { get; set; } = "BCSHRS";
    public string Audience { get; set; } = "BCSHRS";
    public int AccessTokenMinutes { get; set; } = 20;
    public int RefreshTokenMinutes { get; set; } = 40;
    /// <summary>Signing key (>= 32 bytes). NEVER in appsettings: user-secrets / environment (Jwt__Key).</summary>
    public string Key { get; set; } = "";
}

/// <summary>Rules that come from the legacy Web.config / stored procedures.</summary>
public class SecurityPolicyOptions
{
    public int PasswordExpiryInDays { get; set; } = 90;          // Web.config appSettings PasswordExpiryInDays
    public int MaxInvalidPasswordAttempts { get; set; } = 5;     // aspnet_Membership_UpdateUserInfo is called with 5
    public int PasswordAttemptWindowMinutes { get; set; } = 20;  //  ... and a 20-minute window
    public int ResetRequestValidMinutes { get; set; } = 30;      // Account/ResetPassword.aspx.cs: MinuteDiff > 30 => expired
    public string ApplicationName { get; set; } = "/BCSHRS";
    /// <summary>Passphrase of the encrypted service period (tt_companies.valid_from / valid_to) of the admin login; legacy DesktopProvider.DecryptData key. NEVER in appsettings: user-secrets / environment (Security__DesktopLicenseKey).</summary>
    public string DesktopLicenseKey { get; set; } = "";
}

/// <summary>One-time codes. Legacy: 6 digits, session lifetime, no attempt limit. Here: crypto RNG, 20 min, 5 attempts.</summary>
public class OtpOptions
{
    /// <summary>Emergency switch (new, not legacy): false = the LOGIN of members and admins needs no code (the API answers Authenticated with tokens at once),
    /// e.g. while the SMS / mail gateway is down. Forgot-password keeps its code (without it anyone could reset any password). Default true.</summary>
    public bool Enabled { get; set; } = true;
    public int CodeLength { get; set; } = 6;
    public int TtlMinutes { get; set; } = 20;
    public int MaxAttempts { get; set; } = 5;
    public int MaxSends { get; set; } = 3;
    /// <summary>New (rate limit): codes one ACCOUNT can get in an hour over all its challenges (login + forgot), so a script that starts new challenges cannot flood one person's SMS / e-mail. 0 = off.</summary>
    public int MaxSendsPerAccountPerHour { get; set; } = 10;
    /// <summary>Development only: write the code to the log instead of sending it.</summary>
    public bool UseLogSender { get; set; } = false;
}

/// <summary>MobiReach SMS gateway (legacy RecoverPasswordManager.SendSMS). Credentials: user-secrets / environment only.</summary>
public class SmsOptions
{
    public string BaseUrl { get; set; } = "https://api.mobireach.com.bd";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Sender { get; set; } = "BCSHRS";
}

/// <summary>SMTP (legacy EmailSender: SSL). Credentials: user-secrets / environment only.</summary>
public class EmailOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string From { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
}

public class EmailVerificationOptions
{
    public string PublicApiBaseUrl { get; set; } = "";
    /// <summary>The address of the React site: the verification mail links to {PublicWebBaseUrl}/verify-email?userId=..&amp;token=.. (the page asks the API and shows the result). Empty = the link is the API's own.</summary>
    public string PublicWebBaseUrl { get; set; } = "";
}
