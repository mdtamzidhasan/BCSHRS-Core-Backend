using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.EmployeeBasicInfoManager;

public record BankRow(string BankName, string Description);
public record BankBranchRow(string BankName, string BranchName, string Description);

/// <summary>
/// The setup lists of the employee page (legacy EmployeeBasicInfoController -> EmployeeBasicInfoManager / BankManager -> EmployeeDB / BankDB): salary circles,
/// tax zones, banks and bank branches, each with its stored procedure of the company database. A save / delete answers like the legacy: the refreshed list when
/// a row was affected, null when none.
/// </summary>
public class EmployeeSetupService
{
    private readonly IConfiguration _config;
    private readonly EmployeeBasicInfoService _lists;
    public EmployeeSetupService(IConfiguration config, EmployeeBasicInfoService lists) { _config = config; _lists = lists; }

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static object Db(string? v) => (object?)v ?? DBNull.Value;

    private async Task<int> ExecAsync(string domain, string sp, Action<SqlCommand> parameters, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sp, conn) { CommandType = CommandType.StoredProcedure };
        parameters(cmd);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<List<T>?> ReadAsync<T>(string domain, string sp, Action<SqlCommand> parameters, Func<SqlDataReader, T> row, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sp, conn) { CommandType = CommandType.StoredProcedure };
        parameters(cmd);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var list = new List<T>();
        while (await r.ReadAsync(ct)) list.Add(row(r));
        return list;
    }

    // ---- salary circles / tax zones: SaveSalaryCircle, DeleteSalaryCircle, SaveTaxZone, DeleteTaxZone ---------------------------------------------
    public async Task<List<string>?> SaveSalaryCircleAsync(string domain, string? circle, string? circleOld, CancellationToken ct) =>
        await ExecAsync(domain, "sp_InsertUpdateSalaryCircle", c => { c.Parameters.AddWithValue("@SalaryCircle", Db(circle)); c.Parameters.AddWithValue("@SalaryCircleOld", Db(circleOld)); }, ct) > 0
            ? await _lists.SalaryCirclesAsync(domain, ct) : null;

    public async Task<List<string>?> DeleteSalaryCircleAsync(string domain, string? circle, CancellationToken ct) =>
        await ExecAsync(domain, "sp_DeleteSalaryCircle", c => c.Parameters.AddWithValue("@SalaryCircle", Db(circle)), ct) > 0
            ? await _lists.SalaryCirclesAsync(domain, ct) : null;

    public async Task<List<string>?> SaveTaxZoneAsync(string domain, string? zone, string? zoneOld, CancellationToken ct) =>
        await ExecAsync(domain, "sp_InsertUpdateTaxZone", c => { c.Parameters.AddWithValue("@taxZone", Db(zone)); c.Parameters.AddWithValue("@taxZoneOld", Db(zoneOld)); }, ct) > 0
            ? await _lists.TaxZonesAsync(domain, ct) : null;

    public async Task<List<string>?> DeleteTaxZoneAsync(string domain, string? zone, CancellationToken ct) =>
        await ExecAsync(domain, "sp_DeleteTaxZone", c => c.Parameters.AddWithValue("@taxZone", Db(zone)), ct) > 0
            ? await _lists.TaxZonesAsync(domain, ct) : null;

    // ---- banks (BankDB) ---------------------------------------------------------------------------------------------------------------------------
    public Task<List<string>?> CompanyBanksAsync(string domain, string companyCode, CancellationToken ct) =>
        ReadAsync(domain, "sp_GetCompanyBank", c => c.Parameters.AddWithValue("@companyCode", companyCode), r => r.GetString(0), ct);

    public Task<List<BankRow>?> BanksAsync(string domain, CancellationToken ct) =>
        ReadAsync(domain, "sp_GetBanks", _ => { }, r => new BankRow(r.GetString(0), r.IsDBNull(1) ? string.Empty : r.GetString(1)), ct);

    public async Task<bool> SaveBankAsync(string domain, string? name, string? description, string? nameOld, CancellationToken ct) =>
        await ExecAsync(domain, "sp_InsertUpdateBank", c =>
        {
            c.Parameters.AddWithValue("@bankName", Db(name)); c.Parameters.AddWithValue("@description", Db(description)); c.Parameters.AddWithValue("@bankNameOld", Db(nameOld));
        }, ct) > 0;

    public async Task<bool> DeleteBankAsync(string domain, string? name, CancellationToken ct) =>
        await ExecAsync(domain, "sp_DeleteBank", c => c.Parameters.AddWithValue("@bankName", Db(name)), ct) > 0;

    // ---- bank branches ----------------------------------------------------------------------------------------------------------------------------
    public Task<List<BankBranchRow>?> BranchesAsync(string domain, string? bank, CancellationToken ct) =>
        ReadAsync(domain, "sp_GetEmployeeBankBranch", c => c.Parameters.AddWithValue("@bank", Db(bank)),
            r => new BankBranchRow(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? string.Empty : r.GetString(2)), ct);

    /// <summary>GetEmployeeBankBranch: only the branch names (column 1 of the same SP).</summary>
    public Task<List<string>?> EmployeeBranchNamesAsync(string domain, string? bank, CancellationToken ct) =>
        ReadAsync(domain, "sp_GetEmployeeBankBranch", c => c.Parameters.AddWithValue("@bank", Db(bank)), r => r.GetString(1), ct);

    public Task<List<string>?> CompanyBranchesAsync(string domain, string companyCode, string? bank, CancellationToken ct) =>
        ReadAsync(domain, "sp_GetCompanyBankBranch", c => { c.Parameters.AddWithValue("@bank", Db(bank)); c.Parameters.AddWithValue("@CompanyCode", companyCode); }, r => r.GetString(0), ct);

    public Task<List<string>?> CompanyAccountsAsync(string domain, string companyCode, string? bank, string? branch, CancellationToken ct) =>
        ReadAsync(domain, "sp_GetCompanyBankAccount",
            c => { c.Parameters.AddWithValue("@bank", Db(bank)); c.Parameters.AddWithValue("@CompanyCode", companyCode); c.Parameters.AddWithValue("@Branch", Db(branch)); }, r => r.GetString(0), ct);

    public async Task<bool> SaveBranchAsync(string domain, string? bank, string? branch, string? description, string? branchOld, CancellationToken ct) =>
        await ExecAsync(domain, "sp_InsertUpdateBankBranch", c =>
        {
            c.Parameters.AddWithValue("@bankName", Db(bank)); c.Parameters.AddWithValue("@branchName", Db(branch));
            c.Parameters.AddWithValue("@description", Db(description)); c.Parameters.AddWithValue("@branchNameOld", Db(branchOld));
        }, ct) > 0;

    public async Task<bool> DeleteBranchAsync(string domain, string? bank, string? branch, CancellationToken ct) =>
        await ExecAsync(domain, "sp_DeleteBankBranch", c => { c.Parameters.AddWithValue("@bankName", Db(bank)); c.Parameters.AddWithValue("@branchName", Db(branch)); }, ct) > 0;
}
