using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.UserManager;

public record EmployeeInfo(string CompanyCode, string EmployeeCode, string? Name, string? Email, string? Mobile, string? JobStatus);

/// <summary>
/// The employee record in the company database (HRPack of BCSHRS1..BCSHRS4). The member login needs it for the job status (must be "Active")
/// and for the mobile number of the OTP; the forgot-password wizard for the e-mail and the mobile number.
/// </summary>
public interface IEmployeeDirectory
{
    /// <summary>User_CheckEmployeeCredentials (legacy Register.aspx): validates employee, company and e-mail together.</summary>
    Task<bool> CheckRegistrationCredentialsAsync(string domain, string companyCode, string employeeCode, string email, CancellationToken ct = default);

    /// <summary>user_SelectEmployeeDetailsSingleItem (legacy ReportManager.GetEmployeeDetails): job_status, mobile, name.</summary>
    Task<EmployeeInfo?> GetDetailsAsync(string domain, string companyCode, string employeeCode, CancellationToken ct = default);

    /// <summary>User_GetEmployee (legacy UserManager.GetEmployeeWithCredential): e-mail, mobile, name.</summary>
    Task<EmployeeInfo?> GetContactAsync(string domain, string companyCode, string employeeCode, CancellationToken ct = default);
}

public class HrpackEmployeeDirectory : IEmployeeDirectory
{
    private readonly IConfiguration _config;
    private readonly ILogger<HrpackEmployeeDirectory> _log;
    public HrpackEmployeeDirectory(IConfiguration config, ILogger<HrpackEmployeeDirectory> log) { _config = config; _log = log; }

    public async Task<bool> CheckRegistrationCredentialsAsync(string domain, string companyCode, string employeeCode, string email, CancellationToken ct = default)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs))
        {
            _log.LogError("No connection string named '{Domain}' for the company database.", domain);
            return false;
        }

        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("User_CheckEmployeeCredentials", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@employeeId", employeeCode);
        cmd.Parameters.AddWithValue("@companyId", companyCode);
        cmd.Parameters.AddWithValue("@emailId", email);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct);
    }

    private static string? Str(SqlDataReader r, string col)
    {
        int o; try { o = r.GetOrdinal(col); } catch (IndexOutOfRangeException) { return null; }
        return r.IsDBNull(o) ? null : Convert.ToString(r.GetValue(o));
    }

    private async Task<EmployeeInfo?> QueryAsync(string domain, string proc, string codeParam, string companyParam, string companyCode, string employeeCode, CancellationToken ct)
    {
        var cs = _config.GetConnectionString(domain);      // connection name = the company's domain: BCSHRS1..BCSHRS4
        if (string.IsNullOrEmpty(cs)) { _log.LogError("No connection string named '{Domain}' for the company database.", domain); return null; }

        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(proc, conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue(codeParam, employeeCode);
        cmd.Parameters.AddWithValue(companyParam, companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new EmployeeInfo(companyCode, Str(r, "code") ?? employeeCode, Str(r, "ename"), Str(r, "email"), Str(r, "mobile"), Str(r, "job_status"));
    }

    public Task<EmployeeInfo?> GetDetailsAsync(string domain, string companyCode, string employeeCode, CancellationToken ct = default) =>
        QueryAsync(domain, "user_SelectEmployeeDetailsSingleItem", "@employee_code", "@company_code", companyCode, employeeCode, ct);

    public Task<EmployeeInfo?> GetContactAsync(string domain, string companyCode, string employeeCode, CancellationToken ct = default) =>
        QueryAsync(domain, "User_GetEmployee", "@employeeId", "@companyId", companyCode, employeeCode, ct);
}
