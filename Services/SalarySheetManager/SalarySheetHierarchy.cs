using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.SalarySheetManager;

/// <summary>One cost-centre row of proc_sal_sheet_CC_emp_new (legacy FillDataRecordSalaryItemforAll).</summary>
public record CostCenterItemRow(string CostCenterCode, string CostCenter, string EmployeeCode, string EmployeeName, string Category, int Sl, string Item, decimal Amount);

/// <summary>One row of proc_sal_sheet_locCC_emp_cat (legacy FillDataRecordLocationCostcenterSummary).</summary>
public record LocationCostCenterItemRow(string BranchCode, string BranchName, string CostCenter, string Category, int Sl, string Item, decimal Amount);

/// <summary>A line of the nested tables: a group (cost centre / location, bold) with its children (employees / cost centres).</summary>
public record HierarchyNode(string? Code, string Name, IReadOnlyList<decimal> Salary, decimal SalarySubTotal, IReadOnlyList<decimal> Deductions, decimal DeductionSubTotal, decimal NetPayable,
    IReadOnlyList<HierarchyNode>? Children);

public record HierarchyReport(
    string CompanyName, int ReportId, string ReportHeader, IReadOnlyList<string> HeaderLines, string PeriodFrom, string PeriodTo, bool NoRecord, string? NoRecordMessage,
    IReadOnlyList<string> SalaryColumns, IReadOnlyList<string> DeductionColumns, IReadOnlyList<HierarchyNode> Groups, Dictionary<string, object?>? Total);

/// <summary>
/// Step 5.3: Member/CostcenterReportViewer.aspx (all cost centres, reportId 3 without a cost centre) and Member/LoactionCostcenterSummaryViewer.aspx (reportId 10).
/// Same SPs, same Page_Load pivot and the same aspx arithmetic as the salary-sheet viewer family — with the differences listed in docs/MIGRATION-STEPS.md
/// (columns always by name; every amount is made positive before it is added up, so deductions are positive and net payable = salary minus deductions).
/// </summary>
public partial class SalarySheetService
{

    // ---- the SPs --------------------------------------------------------------------------------------------------------------------------------------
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

    private static string Txt(SqlDataReader r, string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
    private static int SlOf(SqlDataReader r) => r.IsDBNull(r.GetOrdinal("SL")) ? 0 : Convert.ToInt32(r["SL"]);
    private static decimal AmtOf(SqlDataReader r) => r.IsDBNull(r.GetOrdinal("amt")) ? 0m : r.GetDecimal(r.GetOrdinal("amt"));

    /// <summary>CostcenterReportViewer: SalarySheetManager.GetCostcenterDetailedforAll → SP proc_sal_sheet_CC_emp_new(company, months, currency); the page's emp_cat is not passed.</summary>
    public async Task<HierarchyReport> BuildCostCenterAllAsync(string domain, CompanyInformationModel company, int absStart, int absEnd, string? currency, bool sortOrder, bool groupItem,
        (DateTime Start, DateTime End) period, CancellationToken ct)
    {
        var header = "Salary Sheet-Cost Center wise" + "<br>Costcenter:All" + "<br/> Currency: " + currency;
        string from = period.Start.ToString("MMMM, yyyy", Us), to = period.End.ToString("MMMM, yyyy", Us);
        var items = await RowsAsync(domain, "proc_sal_sheet_CC_emp_new",
            c => { c.Parameters.AddWithValue("@companycode", company.CompanyCode); c.Parameters.AddWithValue("@absmonsl", absStart); c.Parameters.AddWithValue("@absmonsl_2", absEnd); c.Parameters.AddWithValue("@currency", (currency ?? "")); },
            r => new CostCenterItemRow(Txt(r, "costcenter_code"), Txt(r, "costcenter"), Txt(r, "emp_code"), Txt(r, "ename"), Txt(r, "cat"), SlOf(r), Txt(r, "item"), AmtOf(r)), ct);
        if (items is null) return NoRecord(company.CompanyName, 3, header, from, to);
        var (sortedSalary, sortedDeduction) = await SortedListsAsync(domain, company.CompanyCode, sortOrder || groupItem, ct);
        return PivotCostCenterAll(company.CompanyName, 3, header, from, to, items, sortedSalary, sortedDeduction);
    }

    /// <summary>LoactionCostcenterSummaryViewer: GetLocationandCostcenterSummary → SP proc_sal_sheet_locCC_emp_cat(company, months, emp_cat).</summary>
    public async Task<HierarchyReport> BuildLocationCostCenterAsync(string domain, CompanyInformationModel company, int absStart, int absEnd, string? empCat, bool sortOrder, bool groupItem,
        (DateTime Start, DateTime End) period, CancellationToken ct)
    {
        const string header = "Salary Sheet-Location Costcenter Summary";
        string from = period.Start.ToString("MMMM, yyyy", Us), to = period.End.ToString("MMMM, yyyy", Us);
        var items = await RowsAsync(domain, "proc_sal_sheet_locCC_emp_cat",
            c => { c.Parameters.AddWithValue("@companycode", company.CompanyCode); c.Parameters.AddWithValue("@absmonsl", absStart); c.Parameters.AddWithValue("@absmonsl_2", absEnd); c.Parameters.AddWithValue("@emp_cat", (empCat ?? "")); },
            r => new LocationCostCenterItemRow(Txt(r, "br_code"), Txt(r, "br_name"), Txt(r, "costcenter"), Txt(r, "cat"), SlOf(r), Txt(r, "item"), AmtOf(r)), ct);
        if (items is null) return NoRecord(company.CompanyName, 10, header, from, to);
        var (sortedSalary, sortedDeduction) = await SortedListsAsync(domain, company.CompanyCode, sortOrder || groupItem, ct);
        return PivotLocationCostCenter(company.CompanyName, 10, header, from, to, items, sortedSalary, sortedDeduction);
    }

    private async Task<(List<SalCompRow>? Salary, List<SalCompRow>? Deduction)> SortedListsAsync(string domain, string companyCode, bool load, CancellationToken ct) =>
        load ? (await SortedComponentsAsync(domain, companyCode, false, ct), await SortedComponentsAsync(domain, companyCode, true, ct)) : (null, null);

    private static HierarchyReport NoRecord(string companyName, int reportId, string header, string from, string to) =>
        new(companyName, reportId, header, Regex.Split(header, @"<br\s*/?>"), from, to, true, "No record found for the selected period.", [], [], [], null);

    // ---- the pivot shared by the two viewers -------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// The component part of the viewers' foreach: finds the sorted component of the item (by sort name), registers the column and answers the key part
    /// (group name, or the item) and the total key. Same quirk as the salary-sheet viewer: without a group the existence test uses ComponentName but the column is named by the item.
    /// </summary>
    private static (string ExistKey, string Suffix) Classify(string itemName, string category, int sl, List<SalCompRow>? sorted, List<Component> list)
    {
        var comp = sorted?.Find(c => c.SortName == itemName);
        string existKey, suffix;
        if (comp is not null)
        {
            if (!string.IsNullOrEmpty(comp.GroupName)) { existKey = comp.GroupName; suffix = comp.GroupName; }
            else { existKey = comp.ComponentName; suffix = itemName; }
            if (!list.Exists(c => c.Name == existKey))
                list.Add(new Component { Name = !string.IsNullOrEmpty(comp.GroupName) ? comp.GroupName : itemName, Sl = sl, Category = category });
        }
        else
        {
            existKey = itemName; suffix = itemName;
            if (!list.Exists(c => c.Name == existKey)) list.Add(new Component { Name = itemName, Sl = sl, Category = category });
        }
        return (existKey, suffix);
    }

    private static void Add(Dictionary<string, decimal> d, string key, decimal amount) { d[key] = d.TryGetValue(key, out var v) ? v + amount : amount; }

    private static (List<Component> Salary, List<Component> Deduction) NameOrder(List<Component> salary, List<Component> deduction)
    {
        var order = StringComparer.Create(Us, false);                 // these viewers always order the columns by name (the sort-by-SL option is ignored)
        return (salary.OrderBy(c => c.Name, order).ToList(), deduction.OrderBy(c => c.Name, order).ToList());
    }

    /// <summary>One line of the aspx table: the cells of every column from a dictionary, the sub-totals, and net = salary MINUS deduction (legacy).</summary>
    private static HierarchyNode Line(string? code, string name, Dictionary<string, decimal> d, string keyPrefix, List<Component> salary, List<Component> deduction, IReadOnlyList<HierarchyNode>? children)
    {
        decimal salarySub = 0, deductionSub = 0;
        var salaryCells = new List<decimal>(); var deductionCells = new List<decimal>();
        foreach (var c in salary) { var amt = d.TryGetValue(keyPrefix + c.Category + "-" + c.Name, out var v) ? v : 0m; salaryCells.Add(amt); salarySub += amt; }
        foreach (var c in deduction) { var amt = d.TryGetValue(keyPrefix + c.Category + "-" + c.Name, out var v) ? v : 0m; deductionCells.Add(amt); deductionSub += amt; }
        return new HierarchyNode(code, name, salaryCells, salarySub, deductionCells, deductionSub, salarySub - deductionSub, children);
    }

    private static Dictionary<string, object?> TotalLine(IReadOnlyList<HierarchyNode> groups, Dictionary<string, decimal> itemTotals, List<Component> salary, List<Component> deduction)
    {
        decimal Item(string name) => itemTotals.TryGetValue(name, out var v) ? v : 0m;
        return new Dictionary<string, object?>
        {
            ["salary"] = salary.Select(c => Item(c.Name)).ToList(),
            ["salarySubTotal"] = groups.Sum(g => g.SalarySubTotal),
            ["deductions"] = deduction.Select(c => { var a = Item(c.Name); return a < 0 ? a * -1 : a; }).ToList(),     // legacy: abs of the shared total (the amounts are already positive here, so it changes nothing)
            ["deductionSubTotal"] = groups.Sum(g => g.DeductionSubTotal),
            ["netPayable"] = groups.Sum(g => g.NetPayable),
        };
    }

    /// <summary>CostcenterReportViewer.aspx.cs Page_Load + aspx: cost centre (bold, "code-name") → its employees ("code-name").</summary>
    public static HierarchyReport PivotCostCenterAll(string companyName, int reportId, string header, string from, string to, List<CostCenterItemRow> items,
        List<SalCompRow>? sortedSalary, List<SalCompRow>? sortedDeduction)
    {
        var salaryList = new List<Component>(); var deductionList = new List<Component>();
        var costCenters = new List<(string Code, string Name)>();
        var employees = new List<(string CostCenter, string Code, string Name)>();
        var costCenterValues = new Dictionary<string, decimal>();             // legacy CostcenterComponentLists
        var employeeValues = new Dictionary<string, decimal>();               // legacy CostcenterEmployeeComponentLists
        var itemTotals = new Dictionary<string, decimal>();

        foreach (var i in items)
        {
            if (!costCenters.Exists(s => s.Code == i.CostCenterCode)) costCenters.Add((i.CostCenterCode, i.CostCenterCode + "-" + i.CostCenter));
            if (!employees.Exists(c => c.CostCenter == i.CostCenterCode && c.Code == i.EmployeeCode)) employees.Add((i.CostCenterCode, i.EmployeeCode, i.EmployeeCode + "-" + i.EmployeeName));

            var salary = i.Category == "1. Salary";
            var (existKey, suffix) = Classify(i.Item, i.Category, i.Sl, salary ? sortedSalary : sortedDeduction, salary ? salaryList : deductionList);
            var amount = salary ? i.Amount : Math.Abs(i.Amount);                // salary as it is (sign kept, like the all-employee sheet); deductions positive (the SP gives them negative): the sheet is salary minus deductions
            Add(employeeValues, i.CostCenterCode + "-" + i.EmployeeCode + "-" + i.Category + "-" + suffix, amount);
            Add(costCenterValues, i.CostCenterCode + "-" + i.Category + "-" + suffix, amount);
            Add(itemTotals, existKey, amount);
        }
        var (salaryCols, deductionCols) = NameOrder(salaryList, deductionList);

        var groups = costCenters.Select(cc => Line(cc.Code, cc.Name, costCenterValues, cc.Code + "-", salaryCols, deductionCols,
            employees.Where(e => e.CostCenter == cc.Code).Select(e => Line(e.Code, e.Name, employeeValues, cc.Code + "-" + e.Code + "-", salaryCols, deductionCols, null)).ToList())).ToList();

        return new HierarchyReport(companyName, reportId, header, Regex.Split(header, @"<br\s*/?>"), from, to, false, null,
            salaryCols.Select(c => c.Name).ToList(), deductionCols.Select(c => c.Name).ToList(), groups, TotalLine(groups, itemTotals, salaryCols, deductionCols));
    }

    /// <summary>LoactionCostcenterSummaryViewer.aspx.cs Page_Load + aspx: location (bold, "code-name") → its cost centres.</summary>
    public static HierarchyReport PivotLocationCostCenter(string companyName, int reportId, string header, string from, string to, List<LocationCostCenterItemRow> items,
        List<SalCompRow>? sortedSalary, List<SalCompRow>? sortedDeduction)
    {
        var salaryList = new List<Component>(); var deductionList = new List<Component>();
        var branches = new List<(string Code, string Name)>();
        var costCenters = new List<(string Branch, string Name)>();
        var branchValues = new Dictionary<string, decimal>();                 // legacy BranchComponentLists
        var branchCostCenterValues = new Dictionary<string, decimal>();       // legacy BranchCostcenterComponentLists
        var itemTotals = new Dictionary<string, decimal>();

        foreach (var i in items)
        {
            if (!branches.Exists(s => s.Code == i.BranchCode)) branches.Add((i.BranchCode, i.BranchName));
            if (!costCenters.Exists(c => c.Branch == i.BranchCode && c.Name == i.CostCenter)) costCenters.Add((i.BranchCode, i.CostCenter));

            var salary = i.Category == "1. Salary";
            var (existKey, suffix) = Classify(i.Item, i.Category, i.Sl, salary ? sortedSalary : sortedDeduction, salary ? salaryList : deductionList);
            var amount = salary ? i.Amount : Math.Abs(i.Amount);                // salary as it is (sign kept, like the all-employee sheet); deductions positive (the SP gives them negative): the sheet is salary minus deductions
            Add(branchCostCenterValues, i.BranchCode + "-" + i.CostCenter + "-" + i.Category + "-" + suffix, amount);
            Add(branchValues, i.BranchCode + "-" + i.Category + "-" + suffix, amount);
            Add(itemTotals, existKey, amount);
        }
        var (salaryCols, deductionCols) = NameOrder(salaryList, deductionList);

        var groups = branches.Select(b => Line(b.Code, b.Code + "-" + b.Name, branchValues, b.Code + "-", salaryCols, deductionCols,
            costCenters.Where(c => c.Branch == b.Code).Select(c => Line(null, c.Name, branchCostCenterValues, b.Code + "-" + c.Name + "-", salaryCols, deductionCols, null)).ToList())).ToList();

        return new HierarchyReport(companyName, reportId, header, Regex.Split(header, @"<br\s*/?>"), from, to, false, null,
            salaryCols.Select(c => c.Name).ToList(), deductionCols.Select(c => c.Name).ToList(), groups, TotalLine(groups, itemTotals, salaryCols, deductionCols));
    }
}
