using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.SalarySheetManager;

/// <summary>One row of a salary-sheet SP (the legacy BusinessEntities.SalaryItem; only the fields the viewer uses).</summary>
public record SalaryItemRow(string EmployeeCode, string EmployeeName, string Designation, int AbsoluteMonths, string Category, int Sl, string Item, decimal Amount);

/// <summary>A sorted-component row (legacy SalComp): the sort name the SP rows use, the component name and the group.</summary>
public record SalCompRow(string ComponentName, string SortName, string GroupName);

public class SalarySheetParameters
{
    public int ReportId { get; set; }
    public int AbsStart { get; set; }
    public int AbsEnd { get; set; }
    public string? EmpCode { get; set; }
    public string? EmpCat { get; set; }
    public string? CostCenterCode { get; set; }
    public string? CostCenterName { get; set; }
    public string? LocationCode { get; set; }
    public string? LocationName { get; set; }
    public string? DivisionCode { get; set; }
    public string? DivisionName { get; set; }
    public string? Currency { get; set; }
    public bool SortOrder { get; set; }
    public bool GroupItem { get; set; }
}

/// <summary>The table SalarySheetViewer.aspx printed: one row per employee (or per month for report 1), the salary columns, a sub-total, the deduction columns, a sub-total, the net payable.</summary>
public record SalarySheetResult(
    string CompanyName, int ReportId, string ReportHeader, IReadOnlyList<string> HeaderLines, string PeriodFrom, string PeriodTo, bool NoRecord, string? NoRecordMessage,
    IReadOnlyList<string> SalaryColumns, IReadOnlyList<string> DeductionColumns, IReadOnlyList<Dictionary<string, object?>> Rows, Dictionary<string, object?>? Total);

/// <summary>
/// Step 5.2: Member/SalarySheetViewer.aspx. The 11 SPs of SalarySheetManager.GetSalarySheet(reportId ...) and the viewer's own grouping / sorting / totalling, same to same
/// (including its quirks, see docs/MIGRATION-STEPS.md). Reports 3 without a cost centre and 10 belong to other viewers (step 5.3).
/// </summary>
public partial class SalarySheetService
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private readonly IConfiguration _config;
    public SalarySheetService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static object Db(string? v) => (object?)v ?? DBNull.Value;

    // ---- SalarySheetManager.GetSalarySheet: report id -> SP + parameters + header text ------------------------------------------------------------------
    private static (string Sp, Action<SqlCommand> Parameters, string Header)? Plan(SalarySheetParameters p, string companyCode, string? employeeName, string? employeeDesignation)
    {
        void Common(SqlCommand c)
        {
            c.Parameters.AddWithValue("@absmonsl", p.AbsStart);
            c.Parameters.AddWithValue("@absmonsl_2", p.AbsEnd);
        }
        switch (p.ReportId)
        {
            case 1:
                return ("proc_sal_sheet_one_employee", c => { c.Parameters.AddWithValue("@companycode", companyCode); c.Parameters.AddWithValue("@empcode", Db(p.EmpCode)); Common(c); },
                        "Salry Sheet" + "<br>" + employeeName + "," + employeeDesignation);          // "Salry": the legacy text
            case 2:
                return ("proc_sal_sheet_CC_all_emp", c => { c.Parameters.AddWithValue("@companycode", companyCode); Common(c); c.Parameters.AddWithValue("@currency", (p.Currency ?? "")); },
                        "Salary Sheet" + "<br/> Currency: " + p.Currency);                             // the emp_cat of the page is NOT passed to this SP (legacy)
            case 3:
                return ("proc_sal_sheet_costcenter", c => { c.Parameters.AddWithValue("@companycode", companyCode); c.Parameters.AddWithValue("@CostCcode", Db(p.CostCenterCode)); Common(c); c.Parameters.AddWithValue("@currency", (p.Currency ?? "")); },
                        "Salary Sheet-Cost Center wise" + "<br>Costcenter:" + p.CostCenterName + "<br/> Currency: " + p.Currency);
            case 4:
                return ("proc_sal_sheet_CC_summery", c => { c.Parameters.AddWithValue("@companycode", companyCode); Common(c); c.Parameters.AddWithValue("@currency", (p.Currency ?? "")); },
                        "Salary Sheet-Cost Center Summary" + "<br/> Currency: " + p.Currency);       // cost centre and emp_cat are not passed (legacy)
            case 5:
                return ("proc_sal_sheet_loc_emp_cat", c => { c.Parameters.AddWithValue("@companycode", companyCode); c.Parameters.AddWithValue("@brcode", Db(p.LocationCode)); Common(c); c.Parameters.AddWithValue("@emp_cat", (p.EmpCat ?? "")); },
                        "Salary Sheet-Location wise" + "<br>Location:" + p.LocationName);
            case 6:
                return ("proc_sal_sheet_loc_summery_emp_cat", c => { c.Parameters.AddWithValue("@companycode", companyCode); Common(c); c.Parameters.AddWithValue("@emp_cat", (p.EmpCat ?? "")); },
                        "Salary Sheet-Location Summary");
            case 7:
                return ("proc_sal_sheet_div_emp_cat", c => { c.Parameters.AddWithValue("@companycode", companyCode); c.Parameters.AddWithValue("@divcode", Db(p.DivisionCode)); Common(c); c.Parameters.AddWithValue("@emp_cat", (p.EmpCat ?? "")); },
                        "Salary Sheet-Division wise" + "<br>Division:" + p.DivisionName);
            case 8:
            case 9:
            {
                var local = p.ReportId == 8 ? "YES" : "NO";
                return ("proc_sal_sheet_local_expatriate_emp_cat", c => { c.Parameters.AddWithValue("@companycode", companyCode); c.Parameters.AddWithValue("@localemp", local); Common(c); c.Parameters.AddWithValue("@emp_cat", (p.EmpCat ?? "")); },
                        "Salary Sheet-Area wise" + "<br>Category:" + (p.ReportId == 8 ? "Local" : "Expatriate"));
            }
            case 11:
                return ("proc_sal_sheet_CC_all_emp_cat_segregate_tax", c => { c.Parameters.AddWithValue("@companycode", companyCode); Common(c); c.Parameters.AddWithValue("@emp_cat", (p.EmpCat ?? "")); },
                        "Salary Sheet Segregated Tax");
            default:
                return null;
        }
    }

    public static bool IsSupported(int reportId) => reportId is 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 11;

    /// <summary>EmployeeDB.GetItem (SP user_SelectEmployeeDetailsSingleItem): name and designation for the header of report 1.</summary>
    public async Task<(string Name, string Designation)?> EmployeeAsync(string domain, string companyCode, string? empCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectEmployeeDetailsSingleItem", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@employee_code", Db(empCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetString(r.GetOrdinal("ename")), r.GetString(r.GetOrdinal("desig"))) : null;
    }

    private async Task<List<SalaryItemRow>?> ItemsAsync(string domain, string sp, Action<SqlCommand> parameters, bool hasMonth, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sp, conn) { CommandType = CommandType.StoredProcedure };
        parameters(cmd);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var list = new List<SalaryItemRow>();
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        while (await r.ReadAsync(ct))
            list.Add(new SalaryItemRow(S("emp_code"), S("ename"), S("desig"),
                hasMonth ? Convert.ToInt32(r.GetDecimal(r.GetOrdinal("abs_mon_sl"))) : 0,
                S("cat"), r.IsDBNull(r.GetOrdinal("SL")) ? 0 : Convert.ToInt32(r["SL"]),
                S("item"), r.IsDBNull(r.GetOrdinal("amt")) ? 0m : r.GetDecimal(r.GetOrdinal("amt"))));
        return list;
    }

    /// <summary>SalaryComponentDB.GetSortedSalaryComponentsList / GetSortedDeductionComponentsList (positional columns as the legacy: salary 4,5,8; deduction 3,4,8).</summary>
    private async Task<List<SalCompRow>?> SortedComponentsAsync(string domain, string companyCode, bool deduction, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(deduction ? "User_SelectSortedDedeuctComp" : "User_SelectSortedSalaryComp", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        string T(int i) => r.IsDBNull(i) ? string.Empty : r.GetString(i);
        var list = new List<SalCompRow>();
        while (await r.ReadAsync(ct))
            list.Add(deduction ? new SalCompRow(T(3), T(4), T(8)) : new SalCompRow(T(4), T(5), T(8)));
        return list;
    }

    private sealed class Component { public string Name = ""; public int Sl; public string Category = ""; }

    public async Task<SalarySheetResult> BuildAsync(string domain, CompanyInformationModel company, SalarySheetParameters p, (DateTime Start, DateTime End) period, CancellationToken ct)
    {
        string? empName = null, empDesig = null;
        if (p.ReportId == 1)
        {
            var e = await EmployeeAsync(domain, company.CompanyCode, p.EmpCode, ct) ?? throw new KeyNotFoundException("Employee not found.");
            (empName, empDesig) = e;
        }
        var plan = Plan(p, company.CompanyCode, empName, empDesig) ?? throw new ArgumentOutOfRangeException(nameof(p));
        var items = await ItemsAsync(domain, plan.Sp, plan.Parameters, p.ReportId == 1, ct);

        var header = plan.Header;
        var lines = Regex.Split(header, @"<br\s*/?>");
        string from = period.Start.ToString("MMMM, yyyy", Us), to = period.End.ToString("MMMM, yyyy", Us);
        if (items is null)
            return new SalarySheetResult(company.CompanyName, p.ReportId, header, lines, from, to, true, "No record found for the selected period.", [], [], [], null);

        var sortOrder = p.SortOrder;
        if (p.GroupItem) sortOrder = false;                                                    // legacy: grouping switches the sort-by-SL off
        List<SalCompRow>? sortedSalary = null, sortedDeduction = null;
        if (sortOrder || p.GroupItem)
        {
            sortedSalary = await SortedComponentsAsync(domain, company.CompanyCode, false, ct);
            sortedDeduction = await SortedComponentsAsync(domain, company.CompanyCode, true, ct);
        }

        return Pivot(company.CompanyName, p.ReportId, header, from, to, items, sortOrder, p.GroupItem, sortedSalary, sortedDeduction);
    }

    /// <summary>The viewer's Page_Load (grouping, sorting, totals) and the aspx table, on the rows of the SP and the sorted component lists. Pure: no database.</summary>
    public static SalarySheetResult Pivot(string companyName, int reportId, string header, string from, string to, List<SalaryItemRow> items, bool sortOrder, bool groupItem,
        List<SalCompRow>? sortedSalary, List<SalCompRow>? sortedDeduction)
    {
        var p = new { ReportId = reportId, GroupItem = groupItem };
        var lines = Regex.Split(header, @"<br\s*/?>");

        // ---- the viewer's Page_Load, line by line ----------------------------------------------------------------------------------------------------
        var salaryComponents = new List<Component>();
        var deductionComponents = new List<Component>();
        var employeeComponents = new Dictionary<string, decimal>();                           // legacy Hashtable EmployeeComponentLists
        var itemTotals = new Dictionary<string, decimal>();                                   // legacy Hashtable ItemTotals (one table for two kinds of key)
        var employees = new List<(string Code, string Name, string Desig)>();
        var months = new List<int>();

        static void Add(Dictionary<string, decimal> d, string key, decimal amount) { d[key] = d.TryGetValue(key, out var v) ? v + amount : amount; }

        foreach (var item in items)
        {
            if (!employees.Exists(s => s.Code == item.EmployeeCode)) employees.Add((item.EmployeeCode, item.EmployeeName, item.Designation));

            string itemKey;
            if (p.ReportId == 1)
            {
                itemKey = item.AbsoluteMonths + "-" + item.Category;
                if (!months.Exists(m => m == item.AbsoluteMonths)) months.Add(item.AbsoluteMonths);
            }
            else itemKey = item.EmployeeCode + "-" + item.Category;
            Add(itemTotals, itemKey, item.Amount);

            string existKey, empCompKey;
            var isSalary = item.Category == "1. Salary";
            var list = isSalary ? salaryComponents : deductionComponents;
            var sorted = isSalary ? sortedSalary : sortedDeduction;
            SalCompRow? comp = sorted?.Find(c => c.SortName == item.Item);

            if (comp is not null)
            {
                if (!string.IsNullOrEmpty(comp.GroupName))
                {
                    existKey = comp.GroupName;
                    empCompKey = itemKey + "-" + comp.GroupName;
                }
                else
                {
                    // the legacy tests for an existing column by ComponentName but adds the column named by the item's sort name: when the two differ the column is added again for every row
                    existKey = comp.ComponentName;
                    empCompKey = itemKey + "-" + item.Item;
                }
                if (!list.Exists(c => c.Name == existKey))
                    list.Add(new Component { Name = !string.IsNullOrEmpty(comp.GroupName) ? comp.GroupName : item.Item, Sl = item.Sl, Category = item.Category });
            }
            else
            {
                empCompKey = itemKey + "-" + item.Item;
                existKey = item.Item;
                if (!list.Exists(c => c.Name == existKey))
                    list.Add(new Component { Name = item.Item, Sl = item.Sl, Category = item.Category });
            }
            Add(employeeComponents, empCompKey, item.Amount);
            Add(itemTotals, existKey, item.Amount);
        }

        var nameOrder = StringComparer.Create(Us, false);                                  // OrderBy(string) of the legacy server (culture compare)
        List<Component> OrderList(List<Component> l) => sortOrder ? l.OrderBy(c => (char)c.Sl).ToList() : l.OrderBy(c => c.Name, nameOrder).ToList();
        salaryComponents = OrderList(salaryComponents);
        deductionComponents = OrderList(deductionComponents);

        // ---- the aspx table ----------------------------------------------------------------------------------------------------------------------------
        decimal Get(string key) => employeeComponents.TryGetValue(key, out var v) ? v : 0m;
        decimal Total(string key) => itemTotals.TryGetValue(key, out var v) ? v : 0m;

        var rows = new List<Dictionary<string, object?>>();
        decimal totalSalary = 0, totalDeduction = 0, net = 0;
        var index = 1;
        var keyOwners = p.ReportId == 1 ? months.Select(m => (Key: m.ToString(), Code: (string?)null, Name: (string?)null, Desig: (string?)null)).ToList()
                                        : employees.Select(e => (Key: e.Code, Code: (string?)e.Code, Name: (string?)e.Name, Desig: (string?)e.Desig)).ToList();
        foreach (var owner in keyOwners)
        {
            decimal salarySub = 0, deductionSub = 0;
            var salaryCells = new List<decimal>(); var deductionCells = new List<decimal>();
            foreach (var c in salaryComponents) { var amt = Get(owner.Key + "-" + c.Category + "-" + c.Name); salaryCells.Add(amt); salarySub += amt; }
            foreach (var c in deductionComponents) { var amt = Get(owner.Key + "-" + c.Category + "-" + c.Name); deductionCells.Add(amt); deductionSub += amt; }
            var row = new Dictionary<string, object?>();
            if (p.ReportId == 1) row["month"] = int.Parse(owner.Key);
            else
            {
                row["sl"] = index++; row["code"] = owner.Code; row["name"] = owner.Name;
                if (p.ReportId != 4) row["designation"] = owner.Desig;
            }
            row["salary"] = salaryCells; row["salarySubTotal"] = salarySub; row["deductions"] = deductionCells; row["deductionSubTotal"] = deductionSub; row["netPayable"] = salarySub + deductionSub;
            rows.Add(row);
            net += salarySub + deductionSub; totalSalary += salarySub; totalDeduction += deductionSub;
        }

        var total = new Dictionary<string, object?>
        {
            ["salary"] = salaryComponents.Select(c => Total(c.Name)).ToList(), ["salarySubTotal"] = totalSalary,
            ["deductions"] = deductionComponents.Select(c => Total(c.Name)).ToList(), ["deductionSubTotal"] = totalDeduction, ["netPayable"] = net,
        };
        return new SalarySheetResult(companyName, p.ReportId, header, lines, from, to, false, null,
            salaryComponents.Select(c => c.Name).ToList(), deductionComponents.Select(c => c.Name).ToList(), rows, total);
    }
}
