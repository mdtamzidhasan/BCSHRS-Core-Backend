using System.Data;
using System.Text.RegularExpressions;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

namespace BCSHRS.Services.UserManager;

public record MemberProfileResult(bool Ok, int Status, string Message);

/// <summary>
/// Step 11: the two member self-service pages that were still "coming soon".
/// <para><b>Member/AddMobileNo.aspx</b>: the page shows "Your current mobile number is ..." when the employee's mobile number matches the mobile rule (the same rule as the dashboard notification:
/// <c>^(?:\+88|01)?(?:\d{11}|\d{13})$</c>), the member types a number, the same rule is checked ("Invalid mobile number."), then <c>UserManager.AddMobileNo</c> runs the SP
/// <c>sp_AddEmployeeMobileNo</c> on the company's database (<c>UPDATE TT_EMP SET mobile = @mobile WHERE company_code AND code</c>); no row updated = "Can't update employee." (the legacy
/// DBConcurrencyException text, shown in the page); success = the success page.</para>
/// <para><b>Member/ChangeUserName.aspx</b>: the text is trimmed, script tags are removed (the page's regex), then <c>UserManager.ChangeUserName</c> runs <c>usp_ChangeUsername</c>: it renames the
/// membership user (only the user table: the legacy SP does not touch the role rows, that are keyed by the old name). The SP's return codes (1 not found, 2 name taken) are not read; the page treats "no row
/// changed" as failure and shows "Try again..". The legacy page also asked the sign-up page's name check on every key press and kept the button disabled until the name was free. Here the server does the
/// same check (same message "Try again.."). The name is stored as the sign-up stores it (<c>HtmlEncode(checkScript())</c>), because the sign-in looks a name up in that form.</para>
/// </summary>
public class MemberProfileService
{
    public const string InvalidMobile = "Invalid mobile number.";
    public const string CannotUpdateEmployee = "Can't update employee.";
    public const string TryAgain = "Try again..";
    public const int MaxUserNameLength = 120;

    private static readonly Regex MobilePattern = new(@"^(?:\+88|01)?(?:\d{11}|\d{13})$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly IdpDbContext _db;
    private readonly LegacySql _sql;
    private readonly IEmployeeDirectory _employees;
    private readonly IConfiguration _config;
    private readonly IdentityUserManager _users;
    private readonly ILogger<MemberProfileService> _log;
    public MemberProfileService(IdpDbContext db, LegacySql sql, IEmployeeDirectory employees, IConfiguration config, IdentityUserManager users, ILogger<MemberProfileService> log)
    { _db = db; _sql = sql; _employees = employees; _config = config; _users = users; _log = log; }

    public static bool ValidMobile(string? mobile)
    {
        try { return MobilePattern.IsMatch(mobile ?? ""); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    /// <summary>The employee's mobile number if it matches the rule, else null (Page_Load of AddMobileNo.aspx).</summary>
    public async Task<string?> CurrentMobileAsync(string companyCode, string employeeId, CancellationToken ct)
    {
        var company = await _sql.GetCompanyAsync(companyCode, ct);
        if (company is null) return null;
        var employee = await _employees.GetDetailsAsync(company.Value.Domain, companyCode, employeeId, ct);
        return ValidMobile(employee?.Mobile) ? employee!.Mobile : null;
    }

    /// <summary>btnAddMobileNumber_Click.</summary>
    public async Task<MemberProfileResult> AddMobileAsync(string companyCode, string employeeId, string? mobile, CancellationToken ct)
    {
        mobile ??= "";
        if (!ValidMobile(mobile)) return new(false, 400, InvalidMobile);

        var company = await _sql.GetCompanyAsync(companyCode, ct);
        var cs = company is null ? null : _config.GetConnectionString(company.Value.Domain);
        if (string.IsNullOrEmpty(cs)) return new(false, 400, CannotUpdateEmployee);
        try
        {
            await using var conn = new SqlConnection(cs);
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand("sp_AddEmployeeMobileNo", conn) { CommandType = CommandType.StoredProcedure };
            cmd.Parameters.AddWithValue("@emp_code", employeeId);
            cmd.Parameters.AddWithValue("@company_code", companyCode);
            cmd.Parameters.AddWithValue("@mobile", mobile);
            return await cmd.ExecuteNonQueryAsync(ct) > 0 ? new(true, 200, "Your mobile number has been added.") : new(false, 400, CannotUpdateEmployee);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "The mobile number of employee {EmployeeId} ({Company}) could not be saved.", employeeId, companyCode);
            return new(false, 400, ex.Message);       // the legacy page showed the exception text
        }
    }

    /// <summary>btnChangeUsername_Click.</summary>
    public async Task<MemberProfileResult> ChangeUserNameAsync(Guid userId, string? newUserName, CancellationToken ct)
    {
        var name = LegacyPassword.HtmlEncode(LegacyPassword.CheckScript((newUserName ?? "").Trim()));      // the page's trim + script regex; HtmlEncode as the sign-up (and the sign-in lookup) does
        if (name.Length == 0 || name.Length > MaxUserNameLength) return new(false, 400, TryAgain);

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null) return new(false, 400, TryAgain);
        if (await _users.FindByNameAsync(name) is { } other && other.Id != user.Id) return new(false, 400, TryAgain);     // usp_ChangeUsername RETURN(2)

        var result = await _users.SetUserNameAsync(user, name);
        if (!result.Succeeded) { _log.LogWarning("User name change refused for {UserId}: {Errors}", userId, string.Join("; ", result.Errors.Select(e => e.Code))); return new(false, 400, TryAgain); }
        return new(true, 200, "Your username has been changed.");
    }

    /// <summary>The sign-up page's CheckAvailableUserName, used by the page while the member types.</summary>
    public async Task<bool> UserNameAvailableAsync(string? candidate, CancellationToken ct)
    {
        var name = LegacyPassword.HtmlEncode(LegacyPassword.CheckScript((candidate ?? "").Trim()));
        if (name.Length == 0 || name.Length > MaxUserNameLength) return false;
        return await _users.FindByNameAsync(name) is null;
    }
}
