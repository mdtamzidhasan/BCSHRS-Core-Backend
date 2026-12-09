using System.Text.RegularExpressions;

namespace BCSHRS.Security;

/// <summary>The password rules of the legacy pages (Member/ChngPassword.aspx.cs:150, Account/ResetPassword.aspx.cs:183).</summary>
public static class PasswordRules
{
    // at least 8 characters, a digit, a lower case, an upper case and one of @ # $ % ^ + =
    private static readonly Regex PageRule = new(
        @"^.*(?=.{8,})(?=.*[0-9])(?=.*[a-z])(?=.*[A-Z])(?=.*[@#$%^+=]).*$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static bool MeetsPageRule(string password)
    {
        try { return PageRule.IsMatch(password); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    public static bool MeetsRegistrationPageRule(string password)
    {
        return password.Length <= 15 && MeetsPageRule(password);
    }

    public const string ChangePageRuleMessage = "Invalid password formate.";                              // ChngPassword.aspx.cs
    public const string ResetPageRuleMessage = "Invalid Password. Please follow password guidline";       // Account/ResetPassword.aspx.cs
    public const string SameAsOld = "Password cannot be the same as your old password.";                  // CustomMembershipProvider.ChangePassword
    public const string SameAsUserName = "Password cannot be the same as your username.";
    public const string Repeated = "Password can't be repeated for last 8 times.";                        // (the legacy check covers ALL earlier passwords)
}
