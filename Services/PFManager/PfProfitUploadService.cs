using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.PFManager;

public record ProfitMonth(int Value, string Text);

/// <summary>
/// Step 9.3: PFReport/ProfitUpload.aspx (menu "Profit Upload" 53): the page of 9.2 for the monthly profit allocation (PF_PROFIT_ALLOCATION) - the same file reading and preview (that code is the legacy
/// ReadExcelToTest of both pages, one copy here: <see cref="PfBalanceUploadService.ReadAsync"/>), plus a Month drop-down; Save = PFManager.insertUpdateProfitAllocation.
/// </summary>
public class PfProfitUploadService
{
    /// <summary>The "Item Name" list: the decimal properties of the legacy PFProfit class sorted by name - also the PF_PROFIT_ALLOCATION columns they are written to.</summary>
    public static readonly string[] Items = ["CompanyProfit", "EmployeeProfit"];

    private readonly IConfiguration _config;
    public PfProfitUploadService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>GetMonthList = SP user_MonthGetList: the twelve months, value = the month number (mon_yr), text = the name.</summary>
    public async Task<List<ProfitMonth>> MonthsAsync(string domain, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_MonthGetList", conn) { CommandType = CommandType.StoredProcedure };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ProfitMonth>();
        while (await r.ReadAsync(ct)) list.Add(new ProfitMonth(r.GetInt32(r.GetOrdinal("mon_yr")), r.GetString(r.GetOrdinal("mon_name"))));
        return list;
    }

    /// <summary>
    /// The absolute month (year * 100 + month) the legacy Save computed. A PF year with a dash ("2023-2024"): a month ABOVE 6 belongs to the first year, any other to the second - always 6, whatever the PF
    /// year's own start month is (a PF year of January - December written "2023-2024" would be wrong; the legacy did it that way). A single year ("2023"): that year.
    /// </summary>
    public static int AbsMonthOf(string pfYear, int month)
    {
        if (pfYear.Contains('-'))
        {
            var parts = pfYear.Split('-');
            return month > 6 ? Convert.ToInt32(parts[0]) * 100 + month : Convert.ToInt32(parts[1]) * 100 + month;
        }
        return Convert.ToInt32(pfYear) * 100 + month;
    }

    /// <summary>
    /// "Save" (insertUpdateProfitAllocation): for every row whose employee exists in the company: when ANY PF_PROFIT_ALLOCATION row has this employee code and absolute month, UPDATE the chosen column of the row of
    /// (company, employee, absolute month), else INSERT a row (company, PF year, absolute month, month name, employee, the column). LEGACY QUIRK KEPT: the "does it exist" check does not look at the company, so
    /// when another company has a row for the same employee code and month, nothing is written for this company (the UPDATE matches no row) and nothing is reported. Every row is its own statement; a failure
    /// is reported (quotes and line breaks removed) and the others go on. The legacy built the SQL by string concatenation; the item must be one of <see cref="Items"/> and the value is a decimal parameter.
    /// </summary>
    public async Task<(int Saved, List<string> Errors)> SaveAsync(string domain, string company, string item, string pfYear, int month, string monthName, IEnumerable<(string Code, decimal Amount)> rows, CancellationToken ct)
    {
        if (!Items.Contains(item)) throw new ArgumentException("Unknown item.", nameof(item));
        var absMonth = AbsMonthOf(pfYear, month);
        var saved = 0;
        var errors = new List<string>();
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        foreach (var (code, amount) in rows)
        {
            try
            {
                await using (var who = new SqlCommand("Select count(*) from tt_emp where code=@code and company_code=@company", conn))
                {
                    who.Parameters.AddWithValue("@code", code);
                    who.Parameters.AddWithValue("@company", company);
                    if ((int)(await who.ExecuteScalarAsync(ct))! == 0) continue;
                }
                int existing;
                await using (var exists = new SqlCommand("SELECT count(Id) FROM PF_PROFIT_ALLOCATION WHERE EmployeeCode=@code and AbsMonYear=@abs", conn))
                {
                    exists.Parameters.AddWithValue("@code", code);
                    exists.Parameters.AddWithValue("@abs", absMonth);
                    existing = (int)(await exists.ExecuteScalarAsync(ct))!;
                }
                var sql = existing > 0
                    ? $"UPDATE [PF_PROFIT_ALLOCATION] SET {item} = @value WHERE EmployeeCode=@code AND CompanyCode=@company and AbsMonYear=@abs"
                    : $"INSERT INTO [PF_PROFIT_ALLOCATION] ([CompanyCode], [PFYear],[AbsMonYear],[Month],[EmployeeCode],{item}) VALUES (@company, @year, @abs, @monthName, @code, @value)";
                await using var write = new SqlCommand(sql, conn);
                write.Parameters.AddWithValue("@code", code);
                write.Parameters.AddWithValue("@company", company);
                write.Parameters.AddWithValue("@abs", absMonth);
                write.Parameters.AddWithValue("@value", amount);
                if (existing == 0) { write.Parameters.AddWithValue("@year", pfYear); write.Parameters.AddWithValue("@monthName", monthName); }
                var changed = await write.ExecuteNonQueryAsync(ct);
                if (changed > 0) saved++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { errors.Add(PfBalanceUploadService.Clean(ex.Message)); }
        }
        return (saved, errors);
    }
}
