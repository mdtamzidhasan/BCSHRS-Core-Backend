using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.SalaryComponentManager;

public record SalaryComponentRow(string ComponentCode, string ComponentName, int Section150);

/// <summary>
/// Step 5.5b: Member/Section150Mapping.aspx (menu Section 50 Mapping, 40) — the setup screen that gives every salary component its Section 50 column number
/// (the number the Section 50 report adds the component's amounts to). It uses two methods of the legacy SalaryComponentController:
///   GetSalaryComponentsList -> SalaryComponentManager.GetSalaryComponentList(domain) -> SP User_SelectBasicSalaryComp
///   Save                    -> SalaryComponentManager.UpdateSalComp(list, domain)     -> SP sp_UpdateSalaryComponent per component
/// The table (TT_SAL_COMP) has no company column: the numbers are shared by every company of the database.
/// </summary>
public class Section50MappingService
{
    private readonly IConfiguration _config;
    public Section50MappingService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>SalaryComponentDB.GetSalaryComponentsList: positional columns 0 / 1 / 2 (code, name, sec_150_col); a null number is 0, a null text is "". Empty list when there is no row.</summary>
    public async Task<List<SalaryComponentRow>> ListAsync(string domain, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("User_SelectBasicSalaryComp", conn) { CommandType = CommandType.StoredProcedure };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<SalaryComponentRow>();
        while (await r.ReadAsync(ct))
            list.Add(new SalaryComponentRow(r.IsDBNull(0) ? "" : r.GetString(0), r.IsDBNull(1) ? "" : r.GetString(1), r.IsDBNull(2) ? 0 : r.GetInt32(2)));
        return list;
    }

    /// <summary>
    /// SalaryComponentManager.UpdateSalComp: one SP call per component in the posted order, each on its own connection (no transaction). The first error stops the loop —
    /// the components before it stay saved — and its message is the answer; otherwise "1". The posted list is not validated (the legacy page offered 5…16 only).
    /// </summary>
    public async Task<string> SaveAsync(string domain, IEnumerable<SalaryComponentRow> components, CancellationToken ct)
    {
        try
        {
            foreach (var c in components)
            {
                await using var conn = Open(domain);
                await conn.OpenAsync(ct);
                await using var cmd = new SqlCommand("sp_UpdateSalaryComponent", conn) { CommandType = CommandType.StoredProcedure };
                cmd.Parameters.AddWithValue("@comp_code", (object?)c.ComponentCode ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@sec_150", c.Section150);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            return "1";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
