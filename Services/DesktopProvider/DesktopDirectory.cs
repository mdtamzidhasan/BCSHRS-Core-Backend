using System.Data;
using System.Net.NetworkInformation;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.DesktopProvider;

/// <summary>One TT_USERS row as the legacy <c>UserDB.FillDataRecordUser</c> reads it (the null handling is the legacy one).</summary>
public record DesktopUserRow(
    string UserName, string FullName, string Salt, string PasswordHash, bool IsApproved, bool IsLockedOut,
    DateTime CreatedOn, DateTime LastLoginDate, DateTime LastPasswordChangedDate,
    string Domain, string CompanyCode, string? EmployeeCode, string Mobile, string Email, bool SentMail = false);

/// <summary>tt_companies of the company database: name and the service period (valid_from / valid_to are encrypted, see CryptKci).</summary>
public record DesktopCompanyInfo(string CompanyName, string ValidFrom, string ValidTo);

/// <summary>
/// The admin (desktop user) data of the legacy: TT_USERS lives in the HRPack database of "BCSHRS1" (UserDB.GetUserInfo / UpdateDesktopUserInfo use
/// that connection), the company information, the server date and the invalid-credential log use the connection of the company's domain.
/// </summary>
public interface IDesktopDirectory
{
    /// <summary>SP GetUserInfo(@UserName) on BCSHRS1. Null when there is no such user.</summary>
    Task<DesktopUserRow?> GetUserAsync(string userName, CancellationToken ct = default);

    /// <summary>SP UpdateUserInfo on BCSHRS1: lock counter, window, lock, last login (the SP stamps GETDATE() itself).</summary>
    Task UpdateUserInfoAsync(string userName, bool passwordCorrect, bool updateLastLogin, int maxAttempts, int windowMinutes, DateTime now, string physicalAddress, CancellationToken ct = default);

    /// <summary>SP user_CompanyInformationSelectSingleItem(@aCode) on the domain's database.</summary>
    Task<DesktopCompanyInfo?> GetCompanyInfoAsync(string domain, string companyCode, CancellationToken ct = default);

    /// <summary>SP sp_GetServerDate on the domain's database.</summary>
    Task<DateTime> GetServerDateAsync(string domain, CancellationToken ct = default);

    /// <summary>SP User_InsertUpdateInvalidCredentialLog on the domain's database. The typed password is NOT written (it is an empty string).</summary>
    Task LogInvalidCredentialAsync(string domain, string userName, string? ip, CancellationToken ct = default);

    /// <summary>The admin accounts of TT_USERS on BCSHRS1 (user name + full name) — the "User Name" picker of the user-role assignment page.</summary>
    Task<IReadOnlyList<(string UserName, string FullName)>> ListUsersAsync(CancellationToken ct = default);

    /// <summary>SP GetPasswordChangeLogs(@UserName) on BCSHRS1: the last 8 password hashes of the admin (newest first), TT_Passwd_Log.</summary>
    Task<IReadOnlyList<(string Password, string Salt)>> GetPasswordLogsAsync(string userName, CancellationToken ct = default);

    /// <summary>
    /// DesktopProvider.ChangeDesktopPassword: SP User_UpdatePassword (TT_USERS.passw + passw_change_date) and SP User_InsertUpdatePasswordLog (history row),
    /// in one transaction. (The legacy "...New" variant also marks the reset request used in the Membership database; that is done in BCSHRS_idp now.)
    /// </summary>
    Task ChangePasswordAsync(string userName, string passwordHash, string salt, CancellationToken ct = default);

    // ---- Member/SuperAdminUI.aspx (TT_SuperAdmin) ---------------------------------------------------------------------------------------------
    /// <summary>SP user_SelectDesktopSuperAdmin on BCSHRS1 (legacy GetAllSuperAdmins): only that database is ever listed.</summary>
    Task<IReadOnlyList<DesktopSuperAdmin>> ListSuperAdminsAsync(CancellationToken ct = default);

    /// <summary>SP User_InsertUpdateSuperAdmin on the database of the CHOSEN domain (legacy CreateDesktopSuperAdmin). Returns the rows written (0 = nothing).</summary>
    Task<int> SaveSuperAdminAsync(int? id, string userName, string domain, bool active, CancellationToken ct = default);

    /// <summary>SP user_DeleteDesktopSuperAdmin on BCSHRS1 whatever the row's domain (legacy DeleteSuperAdmin). Returns the rows deleted.</summary>
    Task<int> DeleteSuperAdminAsync(int id, CancellationToken ct = default);

    // ---- AdminPages/PayrollReportAccess + MonthlyPayrollReportAccess (TT_COMPANIES of the admin's company) -----------------------------------
    Task<CompanyReportAccess?> GetReportAccessAsync(string domain, string companyCode, CancellationToken ct = default);

    /// <summary>SP UpdateCompanyReportAccess: the flags in the legacy order; pf_report is always 0 (the box is commented out in the legacy page), loan_tax is written back unchanged.</summary>
    Task UpdateReportAccessAsync(string domain, string companyCode, CompanyReportAccess access, CancellationToken ct = default);

    /// <summary>SP UpdateCompanyMonthlyReportAccess(@code, @absmon YYYYMM or 0, @no_of_month).</summary>
    Task UpdateMonthlyAccessAsync(string domain, string companyCode, int absMonth, int noOfMonth, CancellationToken ct = default);

    // ---- AdminPages/UploadHeader.aspx ---------------------------------------------------------------------------------------------------------
    /// <summary>Header: inline UPDATE of header_image_path; Signature: SP sp_SaveSignature; Logo: SP sp_SaveLogo (all keyed by the company code).</summary>
    Task SaveImagePathAsync(string domain, string companyCode, string imageType, string path, CancellationToken ct = default);
}

public record DesktopSuperAdmin(int Id, string UserName, string DomainName, bool IsActive);

/// <summary>TT_COMPANIES report-access columns. The *flags* are the report check boxes; CurrentMonth is YYYYMM (0 = every month is enabled).</summary>
public record CompanyReportAccess(
    bool Payslip, bool EmployeeDetails, bool InvestmentLetter, bool TaxComputationMonthly, bool TaxComputationYearly, bool PfCertificate,
    bool SalaryCertificate, bool CostToTheCompany, bool Pdf, bool RecognizedPf, bool LoanTaxReport, int CurrentMonth, int NoOfMonth);

public class HrpackDesktopDirectory : IDesktopDirectory
{
    private const string UserDatabase = "BCSHRS1";        // legacy: AppConfiguration.GetConnectionString("BCSHRS1")

    private readonly IConfiguration _config;
    public HrpackDesktopDirectory(IConfiguration config) => _config = config;

    private SqlConnection Open(string name)
    {
        var cs = _config.GetConnectionString(name);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{name}' for the company database.");
        return new SqlConnection(cs);
    }

    private static string? Str(IDataRecord r, string col) { var o = r.GetOrdinal(col); return r.IsDBNull(o) ? null : Convert.ToString(r.GetValue(o)); }
    private static DateTime? Date(IDataRecord r, string col) { var o = r.GetOrdinal(col); return r.IsDBNull(o) ? null : r.GetDateTime(o); }

    public async Task<DesktopUserRow?> GetUserAsync(string userName, CancellationToken ct = default)
    {
        await using var conn = Open(UserDatabase);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetUserInfo", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@UserName", userName);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;

        var created = Date(r, "create_time") ?? default;                      // legacy: new DateTime() when null
        return new DesktopUserRow(
            Str(r, "usr") ?? "", Str(r, "fullname") ?? "", Str(r, "S") ?? "", Str(r, "passw") ?? "",
            IsApproved: !r.IsDBNull(r.GetOrdinal("is_approved")) && r.GetBoolean(r.GetOrdinal("is_approved")),   // legacy: false when null
            IsLockedOut: !r.IsDBNull(r.GetOrdinal("is_lockout")) && r.GetBoolean(r.GetOrdinal("is_lockout")),
            created,
            Date(r, "last_login_date") ?? created,                            // legacy: CreatedOn when null
            Date(r, "passw_change_date") ?? DateTime.MinValue,                // legacy: DateTime.MinValue when null (= expired)
            Str(r, "domain") ?? UserDatabase, Str(r, "company_code") ?? "", Str(r, "emp_code"),
            Str(r, "mobile") ?? "", Str(r, "email") ?? "",
            SentMail: !r.IsDBNull(r.GetOrdinal("sent_mail")) && r.GetBoolean(r.GetOrdinal("sent_mail")));      // legacy User.SentMail: the admin wants the query mails
    }

    public async Task UpdateUserInfoAsync(string userName, bool passwordCorrect, bool updateLastLogin, int maxAttempts, int windowMinutes, DateTime now, string physicalAddress, CancellationToken ct = default)
    {
        await using var conn = Open(UserDatabase);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("UpdateUserInfo", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@UserName", userName);
        cmd.Parameters.AddWithValue("@IsPasswordCorrect", passwordCorrect);
        cmd.Parameters.AddWithValue("@UpdateLastLoginActivityDate", updateLastLogin);
        cmd.Parameters.AddWithValue("@MaxInvalidPasswordAttempts", maxAttempts);
        cmd.Parameters.AddWithValue("@PasswordAttemptWindow", windowMinutes);
        cmd.Parameters.AddWithValue("@CurrentTimeUtc", now);
        cmd.Parameters.AddWithValue("@LastLoginDate", now);
        cmd.Parameters.AddWithValue("@LastActivityDate", now);
        cmd.Parameters.AddWithValue("@PhysicalAddress", physicalAddress);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<DesktopCompanyInfo?> GetCompanyInfoAsync(string domain, string companyCode, CancellationToken ct = default)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_CompanyInformationSelectSingleItem", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@aCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new DesktopCompanyInfo(Str(r, "cname") ?? "", Str(r, "valid_from") ?? "", Str(r, "valid_to") ?? "");
    }

    public async Task<DateTime> GetServerDateAsync(string domain, CancellationToken ct = default)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetServerDate", conn) { CommandType = CommandType.StoredProcedure };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) && !r.IsDBNull(0) ? r.GetDateTime(0) : DateTime.Now;
    }

    public async Task LogInvalidCredentialAsync(string domain, string userName, string? ip, CancellationToken ct = default)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(
            "DECLARE @id int = NULL, @concurrencyId rowversion; EXEC User_InsertUpdateInvalidCredentialLog @id = @id OUTPUT, @usr = @usr, @passw = @passw, @ip_address = @ip, @concurrencyId = @concurrencyId OUTPUT", conn);
        cmd.Parameters.AddWithValue("@usr", userName.Length > 100 ? userName[..100] : userName);
        cmd.Parameters.AddWithValue("@passw", "");
        cmd.Parameters.AddWithValue("@ip", (object?)ip ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<(string UserName, string FullName)>> ListUsersAsync(CancellationToken ct = default)
    {
        await using var conn = Open(UserDatabase);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SELECT usr, fullname FROM TT_USERS ORDER BY usr", conn);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(string, string)>();
        while (await r.ReadAsync(ct)) list.Add((Str(r, "usr") ?? "", Str(r, "fullname") ?? ""));
        return list;
    }

    public async Task<IReadOnlyList<(string Password, string Salt)>> GetPasswordLogsAsync(string userName, CancellationToken ct = default)
    {
        await using var conn = Open(UserDatabase);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetPasswordChangeLogs", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@UserName", userName);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(string, string)>();
        while (await r.ReadAsync(ct)) list.Add((Str(r, "passw") ?? "", Str(r, "s") ?? ""));
        return list;
    }

    public async Task ChangePasswordAsync(string userName, string passwordHash, string salt, CancellationToken ct = default)
    {
        await using var conn = Open(UserDatabase);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);

        await using (var upd = new SqlCommand("User_UpdatePassword", conn, tx) { CommandType = CommandType.StoredProcedure })
        {
            upd.Parameters.AddWithValue("@usr", userName);
            upd.Parameters.AddWithValue("@passw", passwordHash);
            upd.Parameters.AddWithValue("@s", salt);
            await upd.ExecuteNonQueryAsync(ct);
        }
        await using (var log = new SqlCommand(
            "DECLARE @id int = NULL, @concurrencyId rowversion; EXEC User_InsertUpdatePasswordLog @id = @id OUTPUT, @usr = @usr, @passw = @passw, @s = @s, @concurrencyId = @concurrencyId OUTPUT", conn, tx))
        {
            log.Parameters.AddWithValue("@usr", userName);
            log.Parameters.AddWithValue("@passw", passwordHash);
            log.Parameters.AddWithValue("@s", salt);
            await log.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    // ---- super admins ----------------------------------------------------------------------------------------------------------------------------
    public async Task<IReadOnlyList<DesktopSuperAdmin>> ListSuperAdminsAsync(CancellationToken ct = default)
    {
        await using var conn = Open(UserDatabase);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectDesktopSuperAdmin", conn) { CommandType = CommandType.StoredProcedure };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<DesktopSuperAdmin>();
        while (await r.ReadAsync(ct))
            list.Add(new DesktopSuperAdmin(Convert.ToInt32(r["Id"]), Str(r, "UserName") ?? "", Str(r, "DomainName") ?? "", !r.IsDBNull(r.GetOrdinal("IsActive")) && Convert.ToBoolean(r["IsActive"])));
        return list;
    }

    public async Task<int> SaveSuperAdminAsync(int? id, string userName, string domain, bool active, CancellationToken ct = default)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(
            "DECLARE @id int = @pid, @concurrencyId rowversion; EXEC User_InsertUpdateSuperAdmin @id = @id OUTPUT, @usr = @usr, @domain = @domain, @active = @active, @concurrencyId = @concurrencyId OUTPUT;", conn);
        cmd.Parameters.AddWithValue("@pid", (object?)id ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@usr", userName);
        cmd.Parameters.AddWithValue("@domain", domain);
        cmd.Parameters.AddWithValue("@active", active);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> DeleteSuperAdminAsync(int id, CancellationToken ct = default)
    {
        await using var conn = Open(UserDatabase);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_DeleteDesktopSuperAdmin", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@Id", id);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---- report access ---------------------------------------------------------------------------------------------------------------------------
    public async Task<CompanyReportAccess?> GetReportAccessAsync(string domain, string companyCode, CancellationToken ct = default)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(
            @"SELECT payslip, employee_details, investment_letter, tax_computation_monthly, tax_computation_yearly, pf_certificate, salary_certificate,
                     costtothecompany, pdf, recognized_pf, loan_tax_report, current_month, no_of_month
              FROM TT_COMPANIES WHERE code = @code", conn);
        cmd.Parameters.AddWithValue("@code", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        bool B(string c) { var o = r.GetOrdinal(c); return !r.IsDBNull(o) && Convert.ToBoolean(r.GetValue(o)); }
        int I(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? 0 : Convert.ToInt32(r.GetValue(o)); }
        return new CompanyReportAccess(B("payslip"), B("employee_details"), B("investment_letter"), B("tax_computation_monthly"), B("tax_computation_yearly"),
            B("pf_certificate"), B("salary_certificate"), B("costtothecompany"), B("pdf"), B("recognized_pf"), B("loan_tax_report"), I("current_month"), I("no_of_month"));
    }

    public async Task UpdateReportAccessAsync(string domain, string companyCode, CompanyReportAccess a, CancellationToken ct = default)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("UpdateCompanyReportAccess", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@code", companyCode);
        cmd.Parameters.AddWithValue("@payslip", a.Payslip ? 1 : 0);
        cmd.Parameters.AddWithValue("@employee_details", a.EmployeeDetails ? 1 : 0);
        cmd.Parameters.AddWithValue("@investment_letter", a.InvestmentLetter ? 1 : 0);
        cmd.Parameters.AddWithValue("@tax_computation_monthly", a.TaxComputationMonthly ? 1 : 0);
        cmd.Parameters.AddWithValue("@tax_computation_yearly", a.TaxComputationYearly ? 1 : 0);
        cmd.Parameters.AddWithValue("@pf_report", 0);                                   // legacy: the "Investment report excluding pf" box is hidden, always saved as 0
        cmd.Parameters.AddWithValue("@pf_certificate", a.PfCertificate ? 1 : 0);
        cmd.Parameters.AddWithValue("@salary_certificate", a.SalaryCertificate ? 1 : 0);
        cmd.Parameters.AddWithValue("@costtothecompany", a.CostToTheCompany ? 1 : 0);
        cmd.Parameters.AddWithValue("@pdf", a.Pdf ? 1 : 0);
        cmd.Parameters.AddWithValue("@recognized_pf", a.RecognizedPf ? 1 : 0);
        cmd.Parameters.AddWithValue("@loan_tax", a.LoanTaxReport ? 1 : 0);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpdateMonthlyAccessAsync(string domain, string companyCode, int absMonth, int noOfMonth, CancellationToken ct = default)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("UpdateCompanyMonthlyReportAccess", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@code", companyCode);
        cmd.Parameters.AddWithValue("@absmon", absMonth);
        cmd.Parameters.AddWithValue("@no_of_month", noOfMonth);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ---- upload header ---------------------------------------------------------------------------------------------------------------------------
    public async Task SaveImagePathAsync(string domain, string companyCode, string imageType, string path, CancellationToken ct = default)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        SqlCommand cmd;
        switch (imageType)
        {
            case "Header": cmd = new SqlCommand("UPDATE [dbo].[TT_COMPANIES] SET [header_image_path] = @path WHERE code = @code", conn); break;
            case "Signature": cmd = new SqlCommand("sp_SaveSignature", conn) { CommandType = CommandType.StoredProcedure }; break;
            case "Logo": cmd = new SqlCommand("sp_SaveLogo", conn) { CommandType = CommandType.StoredProcedure }; break;
            case "Footer": cmd = new SqlCommand("sp_SaveHeader", conn) { CommandType = CommandType.StoredProcedure }; break;     // legacy CompanyInfoDB.SaveFooter really calls sp_SaveHeader: the footer path lands in header_image_path (kept, same as the legacy)
            default: return;
        }
        await using (cmd)
        {
            cmd.Parameters.AddWithValue("@path", path);
            cmd.Parameters.AddWithValue("@code", companyCode);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>Legacy UserManager.GetCurrentMACAddress: the web server's own (last) MAC of an up, non-virtual adapter.</summary>
    public static string CurrentMacAddress()
    {
        var mac = "";
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus == OperationalStatus.Up && !nic.Description.Contains("Virtual") && !nic.Description.Contains("Pseudo"))
            {
                var a = nic.GetPhysicalAddress().ToString();
                if (a != "") mac = a;
            }
        }
        return mac;
    }
}
