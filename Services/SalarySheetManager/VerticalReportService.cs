using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.SalarySheetManager;

public record VerticalReport(string CompanyName, string MonthOrPeriod, string Period, List<Dictionary<string, object?>> Rows);

/// <summary>
/// Step 5.1, the two "vertical" reports of the legacy selection page (Member/SalarySheetReport.aspx):
///   VerticalCostCenterSummary.aspx   -> SalarySheetManager.GetCostCenterWiseSummery  -> SP proc_sal_sheet_CC_summery_update
///   VerticalEmployeeSalarySheet.aspx -> SalarySheetManager.GetEmployeeWiseDetails    -> SalarySheetDB.GetEmployeeWiseSummery -> SP proc_sal_sheet_CC_employee_update
/// The SPs do all the work (salary log of the period, deductions switched by the company's opt_ded_*); the page only prints their rows. Neither report applies CalculateLimit.
/// </summary>
public class VerticalReportService
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private readonly IConfiguration _config;
    public VerticalReportService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>The page header: "Month" + "MMM-yyyy" for one month, "Period" + "MMM-yyyy-MMM-yyyy" for a range (decided on year*100+month, as the page).</summary>
    public static (int AbsStart, int AbsEnd, string MonthOrPeriod, string Period) Header(DateTime start, DateTime end)
    {
        var s = start.Year * 100 + start.Month;
        var e = end.Year * 100 + end.Month;
        return s == e
            ? (s, e, "Month", start.ToString("MMM-yyyy", Us))
            : (s, e, "Period", start.ToString("MMM-yyyy", Us) + "-" + end.ToString("MMM-yyyy", Us));
    }

    private static string Text(SqlDataReader r, string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
    private static string? TextOrNull(SqlDataReader r, string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? null : r.GetString(o); }

    /// <summary>
    /// SalarySheetDB.FillDataRecordCostCenterWiseSummery + the page's own columns: a "1. Salary" row is type E with the account text
    /// <c>161-0000000-{s_code}-{sub_code}-00-000-000-0000-00000</c>, every other row is type D with "-". (sub_code is an nchar(50): its trailing spaces are kept, as the legacy printed them.)
    /// Null when the SP returns no row (the legacy redirected back to the selection page).
    /// </summary>
    public async Task<List<Dictionary<string, object?>>?> CostCenterSummaryAsync(string domain, string companyCode, int absStart, int absEnd, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("proc_sal_sheet_CC_summery_update", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companycode", companyCode);
        cmd.Parameters.AddWithValue("@absmonsl", absStart);
        cmd.Parameters.AddWithValue("@absmonsl_2", absEnd);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var rows = new List<Dictionary<string, object?>>();
        while (await r.ReadAsync(ct))
        {
            var category = Text(r, "cat");
            var subCode = TextOrNull(r, "s_code");
            var ccSubCode = TextOrNull(r, "sub_code");
            var salary = category == "1. Salary";
            rows.Add(new Dictionary<string, object?>
            {
                ["costCenterCode"] = Text(r, "costcenter_code"), ["costCenter"] = Text(r, "costcenter"), ["category"] = category,
                ["sl"] = r.IsDBNull(r.GetOrdinal("SL")) ? null : Convert.ToInt32(r["SL"]),
                ["amount"] = r.IsDBNull(r.GetOrdinal("amt")) ? 0m : r.GetDecimal(r.GetOrdinal("amt")),
                ["localCurrencyAmount"] = r.IsDBNull(r.GetOrdinal("lcu_amt")) ? 0d : Convert.ToDouble(r["lcu_amt"]),
                ["item"] = Text(r, "item"), ["subCode"] = subCode, ["costCenterSubCode"] = ccSubCode,
                ["type"] = salary ? "E" : "D",
                ["subCodeText"] = salary ? "161-0000000-" + subCode + "-" + ccSubCode + "-00-000-000-0000-00000" : "-",
            });
        }
        return rows;
    }

    /// <summary>SalarySheetDB.FillDataRecordForVerticalEmployee: employee code, name, designation, category, item, amount (+ local currency amount). Null when no row.</summary>
    public async Task<List<Dictionary<string, object?>>?> EmployeeSheetAsync(string domain, string companyCode, int absStart, int absEnd, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("proc_sal_sheet_CC_employee_update", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companycode", companyCode);
        cmd.Parameters.AddWithValue("@absmonsl", absStart);
        cmd.Parameters.AddWithValue("@absmonsl_2", absEnd);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var rows = new List<Dictionary<string, object?>>();
        while (await r.ReadAsync(ct))
            rows.Add(new Dictionary<string, object?>
            {
                ["employeeCode"] = Text(r, "emp_code"), ["employeeName"] = Text(r, "ename"), ["designation"] = Text(r, "desig"), ["category"] = Text(r, "cat"),
                ["amount"] = r.IsDBNull(r.GetOrdinal("amt")) ? 0m : r.GetDecimal(r.GetOrdinal("amt")),
                ["localCurrencyAmount"] = r.IsDBNull(r.GetOrdinal("lcu_amt")) ? 0d : Convert.ToDouble(r["lcu_amt"]),
                ["item"] = Text(r, "item"),
            });
        return rows;
    }
}
