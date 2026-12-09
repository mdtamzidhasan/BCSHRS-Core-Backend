using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.SalarySheetManager;

/// <summary>A row of proc_sal_sheet_section_150 (legacy FillDataRecordSction150).</summary>
public record Section150Row(string EmployeeCode, string EmployeeName, string Designation, string Tin, int Section150, decimal Amount);

/// <summary>A row of sp_GetTaxChallanDetails (legacy FillTaxChallanDetails).</summary>
public record TaxChallanRow(string EmployeeCode, string ChallanNo, DateTime ChallanDate, string BankName, decimal Amount);

/// <summary>What the legacy took from sp_GetPreviousIncome for the tax-deduction column: prev_tax_ded, tax_refund (null when the SP returns no row).</summary>
public record PreviousIncomeRow(decimal PrevTaxDeduction, decimal TaxRefund);

public record Section50Report(string CompanyName, string ReportHeader, string MonthLabel, bool NoRecord, string? NoRecordMessage, IReadOnlyList<string> Columns, IReadOnlyList<Dictionary<string, object?>> Rows);

/// <summary>
/// Step 5.5: the Section 50 report — Member/NewSection150Mapping.aspx (the page the "Section 50" button of the selection page opens). The salary rows come from
/// proc_sal_sheet_section_150, the cumulative tax deduction from sp_GetPreviousOtherIncome + sp_GetPreviousIncome (one call each per employee), the challans from
/// sp_GetTaxChallanDetails. (Member/Section50ReportViewer.aspx is an older 16-column copy of the same page that nothing links to: not ported.)
/// </summary>
public class Section50Service
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private readonly IConfiguration _config;
    public Section50Service(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static string Txt(SqlDataReader r, string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
    private static decimal Dec(SqlDataReader r, string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? 0m : r.GetDecimal(o); }

    private async Task<List<T>?> RowsAsync<T>(string domain, string sp, Action<SqlCommand> parameters, Func<SqlDataReader, T> row, CancellationToken ct)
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

    public async Task<Section50Report> BuildAsync(string domain, CompanyInformationModel company, DateTime start, DateTime end, string? incomeYear, CancellationToken ct)
    {
        int abs1 = start.Year * 100 + start.Month, abs2 = end.Year * 100 + end.Month;
        var monthName = start.ToString("MMMM", Us);                      // legacy: startPeriod.ToString("MMMM") — passed to the previous-income SPs
        const string header = "Under section 50 of the Income tax ordinance,1984(xxxvi of 1984)";
        var monthLabel = start.ToString("MMMM, yyyy", Us);

        var items = await RowsAsync(domain, "proc_sal_sheet_section_150",
            c => { c.Parameters.AddWithValue("@companycode", company.CompanyCode); c.Parameters.AddWithValue("@absmonsl", abs1); c.Parameters.AddWithValue("@absmonsl_2", abs2); },
            r => new Section150Row(Txt(r, "emp_code"), Txt(r, "ename"), Txt(r, "desig"), Txt(r, "TIN"), r.IsDBNull(r.GetOrdinal("sec_150")) ? 0 : r.GetInt32(r.GetOrdinal("sec_150")), Dec(r, "amt")), ct);
        if (items is null) return new Section50Report(company.CompanyName, header, monthLabel, true, "No record found for the selected period.", Columns, []);

        // per new employee (in the order of first appearance): the two previous-income SPs
        var deductions = new Dictionary<string, decimal>();
        foreach (var code in items.Select(i => i.EmployeeCode).Distinct())
        {
            var others = await RowsAsync(domain, "sp_GetPreviousOtherIncome",
                c => { c.Parameters.AddWithValue("@companyCode", company.CompanyCode); c.Parameters.AddWithValue("@empCode", code); c.Parameters.AddWithValue("@incomeYear", (object?)incomeYear ?? DBNull.Value); c.Parameters.AddWithValue("@monthName", monthName); },
                r => Dec(r, "ded_tax"), ct);
            var previous = (await RowsAsync(domain, "sp_GetPreviousIncome",
                c => { c.Parameters.AddWithValue("@companyCode", company.CompanyCode); c.Parameters.AddWithValue("@empCode", code); c.Parameters.AddWithValue("@incomeYear", (object?)incomeYear ?? DBNull.Value); c.Parameters.AddWithValue("@monthName", monthName); c.Parameters.AddWithValue("@payRef", "Salary/1"); },
                r => new PreviousIncomeRow(Dec(r, "prev_tax_ded"), Dec(r, "tax_refund")), ct))?.FirstOrDefault();      // legacy: the first row only
            var d = CumulativeDeduction(previous, others);
            if (d is { } v) deductions[code] = v;
        }

        var challans = await RowsAsync(domain, "sp_GetTaxChallanDetails",
            c => { c.Parameters.AddWithValue("@companyCode", company.CompanyCode); c.Parameters.AddWithValue("@monthFromSl", abs1); c.Parameters.AddWithValue("@monthToSl", abs2); },
            r => new TaxChallanRow(Txt(r, "emp_code"), Txt(r, "challan_no"), r.GetDateTime(r.GetOrdinal("challan_date")), Txt(r, "bank"), Dec(r, "total_amt")), ct);

        return Pivot(company.CompanyName, header, monthLabel, items, deductions, challans);
    }

    /// <summary>
    /// Page_Load, per new employee: when sp_GetPreviousIncome returned a row, tax deduction = (prev_tax_ded − tax_refund) + the sum of ded_tax of the "other income" rows,
    /// shown as a positive number (negative → × −1). Without that row the employee's value stays 0 (null here), even when other-income rows exist.
    /// </summary>
    public static decimal? CumulativeDeduction(PreviousIncomeRow? previous, IReadOnlyList<decimal>? others)
    {
        if (previous is null) return null;
        var total = (previous.PrevTaxDeduction - previous.TaxRefund) + (others?.Sum() ?? 0m);
        return total > 0 ? total : total * -1;
    }

    public static readonly string[] Columns =
    [
        "Code", "Name of Emplyee", "Designation", "Tin", "Basic Salary", "Bonus, Arrear, Advance, Leave, Overtime", "House Rent Allowance", "Conveyance Allowance", "Medical Allowance",
        "Other Allowances", "Value of Non-cash Benefits: Accommodation", "Value of Non-cash Benefits: Conveyance", "Value of Non-cash Benefits: Other", "Employer's Contribution to RPF/GF/PF",
        "Others (Non-perquisite)", "Total", "Amount of tax deduct", "Challan No.", "Challan Date", "Bank Name", "Amount", "Cumulative deduction in this month of current year", "Remarks",
    ];

    /// <summary>The page's foreach and the aspx row. Pure: no database.</summary>
    public static Section50Report Pivot(string companyName, string header, string monthLabel, List<Section150Row> items, IReadOnlyDictionary<string, decimal> cumulativeDeduction, List<TaxChallanRow>? challans)
    {
        var employees = new List<(string Code, string Name, string Desig, string Tin)>();
        var values = new Dictionary<string, decimal>();                    // legacy EmployeeComponentLists: "employee-section150"
        foreach (var i in items)
        {
            if (!employees.Exists(s => s.Code == i.EmployeeCode)) employees.Add((i.EmployeeCode, i.EmployeeName, i.Designation, i.Tin));
            var key = i.EmployeeCode + "-" + i.Section150;
            values[key] = values.TryGetValue(key, out var v) ? v + i.Amount : i.Amount;      // the abs() of the amount is commented out in the legacy
        }

        // the legacy declares the challan variables once, outside the employee loop: an employee without a challan row shows the previous employee's challan
        string challanNo = "", challanDate = "", bankName = ""; decimal challanAmount = 0;
        var rows = new List<Dictionary<string, object?>>();
        foreach (var e in employees)
        {
            if (challans is not null)
            {
                var c = challans.FirstOrDefault(x => x.EmployeeCode == e.Code);
                if (c is not null) { challanNo = c.ChallanNo; challanDate = c.ChallanDate.ToString("d", Us); bankName = c.BankName; challanAmount = c.Amount; }   // ToShortDateString
            }
            decimal Col(int section) => values.TryGetValue(e.Code + "-" + section, out var v) ? v : 0m;
            decimal col5 = Col(5), col6 = Col(6), col7 = Col(7), col8 = Col(8), col9 = Col(9), col10 = Col(10), col11 = Col(11), col12 = Col(12), col13 = Col(13), col14 = Col(14), col15 = Col(15);
            decimal col26 = 0;
            if (values.TryGetValue(e.Code + "-17", out var raw)) { col26 = raw; if (col26 < 1) col26 = col26 * -1; }     // legacy: "< 1", so 0.5 becomes -0.5 and 0 stays 0
            // section 16 is read by the page but never printed or added
            var total = col5 + col6 + col7 + col8 + col9 + col10 + col11 + col12 + col13 + col14 + col15;
            rows.Add(new Dictionary<string, object?>
            {
                ["code"] = e.Code, ["name"] = e.Name, ["designation"] = e.Desig, ["tin"] = e.Tin,
                ["amounts"] = new List<decimal> { col5, col6, col7, col8, col9, col10, col11, col12, col13, col14, col15 },
                ["total"] = total, ["taxDeducted"] = col26,
                ["challanNo"] = challanNo, ["challanDate"] = challanDate, ["bankName"] = bankName, ["challanAmount"] = challanAmount,
                ["cumulativeDeduction"] = cumulativeDeduction.TryGetValue(e.Code, out var cd) ? cd : 0m, ["remarks"] = "",
            });
        }
        return new Section50Report(companyName, header, monthLabel, false, null, Columns, rows);
    }
}
