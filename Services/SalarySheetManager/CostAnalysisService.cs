using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.SalarySheetManager;

/// <summary>
/// Step 5.4: Member/CostAnalysisReport.aspx + Member/CostAnalysisReportViewer.aspx — the "Variance Report": for every employee and every salary / deduction component,
/// the amount of the END month minus the amount of the START month. Both months come from SP proc_sal_sheet_CC_all (SalarySheetManager.GetAllEmployeeDetailed with one month).
/// Page_Load and the aspx table are ported line by line, quirks included (docs/MIGRATION-STEPS.md).
/// </summary>
public class CostAnalysisService
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private readonly IConfiguration _config;
    public CostAnalysisService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>SalarySheetDB.GetAllEmployeeDetailed(company, domain, abs, abs): SP proc_sal_sheet_CC_all. Null when the SP returns no row.</summary>
    private async Task<List<SalaryItemRow>?> MonthAsync(string domain, string companyCode, int abs, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("proc_sal_sheet_CC_all", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companycode", companyCode);
        cmd.Parameters.AddWithValue("@absmonsl", abs);
        cmd.Parameters.AddWithValue("@absmonsl_2", abs);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        var list = new List<SalaryItemRow>();
        while (await r.ReadAsync(ct))
            list.Add(new SalaryItemRow(S("emp_code"), S("ename"), S("desig"), 0, S("cat"), r.IsDBNull(r.GetOrdinal("SL")) ? 0 : Convert.ToInt32(r["SL"]), S("item"),
                r.IsDBNull(r.GetOrdinal("amt")) ? 0m : r.GetDecimal(r.GetOrdinal("amt"))));
        return list;
    }

    /// <summary>The two SP calls of the viewer: the start month first; the end month only when the start month had rows.</summary>
    public async Task<SalarySheetResult> BuildAsync(string domain, CompanyInformationModel company, DateTime start, DateTime end, CancellationToken ct)
    {
        int abs1 = start.Year * 100 + start.Month, abs2 = end.Year * 100 + end.Month;
        var previous = await MonthAsync(domain, company.CompanyCode, abs1, ct);
        List<SalaryItemRow>? current = null;
        if (previous is not null) current = await MonthAsync(domain, company.CompanyCode, abs2, ct);
        return Pivot(company.CompanyName, start.ToString("MMMM, yyyy", Us), end.ToString("MMMM, yyyy", Us), previous, current);
    }

    private sealed class Comp { public string Name = ""; public int Sl; public string Category = ""; }

    /// <summary>CostAnalysisReportViewer.aspx.cs Page_Load + the aspx table. Pure: no database.</summary>
    public static SalarySheetResult Pivot(string companyName, string from, string to, List<SalaryItemRow>? previous, List<SalaryItemRow>? current)
    {
        var employees = new List<(string Code, string Name, string Desig)>();
        var salary = new List<Comp>(); var deduction = new List<Comp>();
        var currentValues = new Dictionary<string, decimal>();        // legacy EmployeeComponentLists (Hashtable.Add: a repeated key throws)
        var previousValues = new Dictionary<string, decimal>();       // legacy PrevEmployeeComponentLists

        void Take(List<SalaryItemRow> items, Dictionary<string, decimal> values)
        {
            foreach (var item in items)
            {
                if (!employees.Exists(s => s.Code == item.EmployeeCode)) employees.Add((item.EmployeeCode, item.EmployeeName, item.Designation));
                var key = item.EmployeeCode + "-" + item.Category + "-" + item.Item;
                var amount = item.Amount;
                if (item.Category == "1. Salary")
                {
                    if (!salary.Exists(e => e.Name == item.Item)) salary.Add(new Comp { Name = item.Item, Sl = item.Sl, Category = item.Category });
                }
                else
                {
                    amount = amount * -1;                              // the SP returns deductions as negative numbers: positive here
                    if (!deduction.Exists(e => e.Name == item.Item)) deduction.Add(new Comp { Name = item.Item, Sl = item.Sl, Category = item.Category });
                }
                values.Add(key, amount);
            }
        }

        if (previous is not null)
        {
            Take(previous, previousValues);
            if (current is not null)
            {
                Take(current, currentValues);
                salary = salary.OrderBy(c => (char)c.Sl).ToList();
                deduction = deduction.OrderBy(c => (char)c.Sl).ToList();
                employees = employees.OrderBy(e => e.Code, StringComparer.Create(Us, false)).ToList();
            }
        }

        decimal Value(Dictionary<string, decimal> d, string key) => d.TryGetValue(key, out var v) ? v : 0m;
        var rows = new List<Dictionary<string, object?>>();
        foreach (var e in employees)
        {
            decimal salarySub = 0, deductionSub = 0;
            var salaryCells = new List<decimal>(); var deductionCells = new List<decimal>();
            foreach (var c in salary)
            {
                var k = e.Code + "-" + c.Category + "-" + c.Name;
                var diff = Value(currentValues, k) - Value(previousValues, k);
                salaryCells.Add(diff); salarySub += diff;
            }
            foreach (var c in deduction)
            {
                var k = e.Code + "-" + c.Category + "-" + c.Name;
                var diff = Value(currentValues, k) - Value(previousValues, k);
                deductionCells.Add(diff); deductionSub += diff;
            }
            rows.Add(new Dictionary<string, object?>
            {
                ["code"] = e.Code, ["name"] = e.Name, ["designation"] = e.Desig,
                ["salary"] = salaryCells, ["salarySubTotal"] = salarySub, ["deductions"] = deductionCells, ["deductionSubTotal"] = deductionSub,
                ["netPayable"] = salarySub - deductionSub,
            });
        }
        // the legacy never fills ReportHeader and never shows its "No record found" row (the lists are always created); the Total row is commented out in the aspx
        return new SalarySheetResult(companyName, 1, "", [""], from, to, false, null, salary.Select(c => c.Name).ToList(), deduction.Select(c => c.Name).ToList(), rows, null);
    }
}
