using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.SalaryComponentManager;

/// <summary>A row of the sorting page: the component of the company with its Sub Code, SL and group.</summary>
public record SortingRow(string ComponentCode, string ComponentName, string SortName, string SubCode, int Sl, string? GroupId);

/// <summary>A row of the mapping page: a component of the company and whether it is in the chosen group.</summary>
public record MappingRow(string ComponentCode, string ComponentName, bool Selected);

/// <summary>
/// Step 8.2: the two setup pages of the salary components that put them into groups: SalCompSort.aspx (menu 37, Sub Code / SL / Group of every component) and SalaryComponentMapping.aspx (tick the
/// components of one group). Legacy: SalaryComponentController.GetSortedSalaryComponentsList / SaveSortinOrder and GetCompanySalaryComponentsList / GetSalCompCollectionWithGroupId /
/// CreateSalaryCompGrouping, over SalaryComponentManager and the stored procedures named below.
/// </summary>
public class SalaryComponentSetupService
{
    private readonly IConfiguration _config;
    public SalaryComponentSetupService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private record CompanyComponent(string Code, string Name, string SubCode, string SortName, int Sl);
    private record SortedComponent(string Code, string SubCode, int Sl, string GroupId);

    private static string S(SqlDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i);

    /// <summary>
    /// GetSalaryComponentList(company, domain, incomeYear) = SP User_SelectSalaryComp: the components of the company in the income year (TT_COMPANY_COMP), positional columns 1 code, 2 name, 3 s_code,
    /// 4 short name, 6 = ROW_NUMBER (a bigint: the default SL). A missing income year gives an empty list (the legacy sent a null parameter and failed).
    /// </summary>
    private async Task<List<CompanyComponent>> CompanyComponentsAsync(ComponentGroupKind kind, string domain, string company, string? incomeYear, CancellationToken ct)
    {
        var list = new List<CompanyComponent>();
        if (kind.IsDeduction)
        {
            // GetDeductionComponentList(company, domain) = SP User_SelectDeductionComp(@company_code): the 26 fixed deductions D01..D26 of the company (no income year); positional columns
            // 1 code, 2 s_code (the Sub Code), 3 name (null = ""), 4 short name, 5 comp_sl (int)
            await using var dconn = Open(domain);
            await dconn.OpenAsync(ct);
            await using var dcmd = new SqlCommand("User_SelectDeductionComp", dconn) { CommandType = CommandType.StoredProcedure };
            dcmd.Parameters.AddWithValue("@company_code", company);
            await using var dr = await dcmd.ExecuteReaderAsync(ct);
            while (await dr.ReadAsync(ct)) list.Add(new CompanyComponent(S(dr, 1), S(dr, 3), S(dr, 2), S(dr, 4), dr.IsDBNull(5) ? 0 : dr.GetInt32(5)));
            return list;
        }
        if (string.IsNullOrEmpty(incomeYear)) return list;
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("User_SelectSalaryComp", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", company);
        cmd.Parameters.AddWithValue("@income_year", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new CompanyComponent(S(r, 1), S(r, 2), S(r, 3), S(r, 4), r.IsDBNull(6) ? 0 : (int)r.GetInt64(6)));
        return list;
    }

    /// <summary>GetSortedSalaryComponentsList = SP User_SelectSortedSalaryComp: what was saved before. The SP joins the group table, so a row without a (known) group is not returned.</summary>
    private async Task<List<SortedComponent>> SortedAsync(ComponentGroupKind kind, string domain, string company, CancellationToken ct)
    {
        var list = new List<SortedComponent>();
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(kind.SortedProcedure, conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", company);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new SortedComponent(S(r, 2), S(r, kind.IsDeduction ? 5 : 3), r.IsDBNull(6) ? 0 : r.GetInt32(6), S(r, 7)));         // the deduction SP lists s_code and short name the other way round
        return list;
    }

    /// <summary>
    /// The sorting page's list: every component of the company; a component that has a saved row takes its Sub Code, SL and Group from it (the first saved row of that code, as the legacy
    /// FirstOrDefault), the others keep the defaults of the company list (Sub Code = the code, SL = the row number, no group). The legacy read the saved list once per component; once is the same answer.
    /// </summary>
    public async Task<List<SortingRow>> SortingListAsync(ComponentGroupKind kind, string domain, string company, string? incomeYear, CancellationToken ct)
    {
        var components = await CompanyComponentsAsync(kind, domain, company, incomeYear, ct);
        var sorted = await SortedAsync(kind, domain, company, ct);
        var rows = new List<SortingRow>();
        foreach (var c in components)
        {
            var s = sorted.FirstOrDefault(x => x.Code == c.Code);
            rows.Add(s is null ? new SortingRow(c.Code, c.Name, c.SortName, c.SubCode, c.Sl, null) : new SortingRow(c.Code, c.Name, c.SortName, s.SubCode, s.Sl, s.GroupId));
        }
        return rows;
    }

    /// <summary>
    /// SaveSortinOrder -> UpdateSortedSalComp: one call of SP user_UpdateSortedSalaryComp per row, each on its own connection, no transaction; the first error stops the loop (the rows before it stay saved)
    /// and its message is the answer, otherwise "1". The SP inserts a row for a component that has none and updates the row otherwise. The company is the caller's (the legacy took it from the posted rows).
    /// Like the SP's parameters, the component name is cut to 20 characters.
    /// </summary>
    public async Task<string> SaveSortingAsync(ComponentGroupKind kind, string domain, string company, IEnumerable<SortingRow> rows, CancellationToken ct)
    {
        try
        {
            foreach (var row in rows)
            {
                await using var conn = Open(domain);
                await conn.OpenAsync(ct);
                await using var cmd = new SqlCommand(kind.SaveSortedProcedure, conn) { CommandType = CommandType.StoredProcedure };
                cmd.Parameters.AddWithValue("@company_code", company);
                cmd.Parameters.AddWithValue("@comp_code", row.ComponentCode ?? "");
                cmd.Parameters.AddWithValue("@comp_name", row.ComponentName ?? "");
                cmd.Parameters.AddWithValue("@sname", row.SortName ?? "");
                cmd.Parameters.AddWithValue("@s_code", row.SubCode ?? "");
                cmd.Parameters.AddWithValue("@comp_sl", row.Sl);
                cmd.Parameters.AddWithValue("@group_id", string.IsNullOrEmpty(row.GroupId) ? DBNull.Value : row.GroupId);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            return "1";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// The mapping page's list for one group: the company's components with Selected = the component is in the group's log (SP user_SelectSalCompGroupLog, which builds its SQL from the group id as text:
    /// the quotes are doubled here so the id cannot change the statement - a security fix). No group = nothing ticked (the page showed the plain list).
    /// </summary>
    public async Task<List<MappingRow>> MappingListAsync(ComponentGroupKind kind, string domain, string company, string? incomeYear, string groupId, CancellationToken ct)
    {
        var components = await CompanyComponentsAsync(kind, domain, company, incomeYear, ct);
        var inGroup = new HashSet<string>();
        if (!string.IsNullOrEmpty(groupId))
        {
            await using var conn = Open(domain);
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand(kind.LogSelectProcedure, conn) { CommandType = CommandType.StoredProcedure };
            cmd.Parameters.AddWithValue("@company_code", company.Replace("'", "''"));
            cmd.Parameters.AddWithValue("@group_id", groupId.Replace("'", "''"));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) inGroup.Add(S(r, 3));
        }
        return components.Select(c => new MappingRow(c.Code, c.Name, inGroup.Contains(c.Code))).ToList();
    }

    /// <summary>
    /// CreateSalaryCompGrouping: in ONE transaction delete the group's mapping rows, then insert one row (SP user_SalCompGroupLogInsertUpdateSingleItem) for every ticked component. The legacy delete
    /// worked on the group id only, in every company; here it is the caller's company (a security fix). A component can be in one group only (the key is company + component): a component that is in another
    /// group makes the whole save fail and nothing changes (the legacy answered an unhandled HTTP 500). Returns null when saved, else the message.
    /// </summary>
    public async Task<string?> SaveMappingAsync(ComponentGroupKind kind, string domain, string company, string groupId, IEnumerable<string> componentCodes, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            await using (var del = new SqlCommand($"DELETE FROM {kind.LogTable} WHERE group_id = @group_id AND company_code = @company", conn, tx))
            {
                del.Parameters.AddWithValue("@group_id", groupId);
                del.Parameters.AddWithValue("@company", company);
                await del.ExecuteNonQueryAsync(ct);
            }
            foreach (var code in componentCodes.Distinct())
            {
                await using var cmd = new SqlCommand(kind.LogInsertProcedure, conn, tx) { CommandType = CommandType.StoredProcedure };
                cmd.Parameters.AddWithValue("@company_code", company);
                cmd.Parameters.AddWithValue("@group_id", groupId);
                cmd.Parameters.AddWithValue("@comp_code", code);
                cmd.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Direction = ParameterDirection.InputOutput, Value = DBNull.Value });
                cmd.Parameters.Add(new SqlParameter("@ConcurrencyId", SqlDbType.Binary, 8) { Direction = ParameterDirection.InputOutput, Value = DBNull.Value });
                try { await cmd.ExecuteNonQueryAsync(ct); }
                catch (SqlException ex) when (ex.Number == 2627) { await tx.RollbackAsync(ct); return $"Component {code} is already in another group."; }
            }
            await tx.CommitAsync(ct);
            return null;
        }
        catch { await tx.RollbackAsync(ct); throw; }
    }
}
