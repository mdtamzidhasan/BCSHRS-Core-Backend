using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

/// <summary>One row of the reimbursement of an employee for a month (SP CostToTheCompanySingleEmployee over PR_COMPANY_EXP): the component and its amount (cash + non-cash), with the header and bank data every row carries.</summary>
public record CostLine(string CompanyName, string MonthName, DateTime PrintDate, string ComponentName, decimal Amount, string BankName, string BankBranch, string BankAccount);

/// <summary>
/// Step 7.8 / A8: "Cost to the Company" = "Reimbursement of Expense Claims Payment" — member (CosttotheCompany2), admin single (CosttotheCompany1) and the admin list / "Print" (GetCosttotheCompanyEmployeeList,
/// PrintCosttotheCompany). All call ReportManager.CreateResponsiveCosttotheCompany (the older CreateCosttotheCompanyReport is not used by these pages). It has NO month gate: no "awaiting approval" and no
/// "N months" limit (the legacy never called CalculateLimit here).
/// </summary>
public partial class MemberReportService
{
    /// <summary>The permission texts: the legacy spelled the CanRead = false text with two spaces before "data".</summary>
    public const string NoCostPermission = "Sorry, You have not enough permission to read cost to the company  data.";
    public const string NoCostAccess = "You don't have access to view your reinbursement report. Please contact your HR or payroll contact point at BCS.";
    /// <summary>What the legacy answered when the employee has no reimbursement in the month: the bare word "sorry".</summary>
    public const string CostNotAvailable = "sorry";

    /// <summary>CostToTheCompanyDB.GetCostToTheCompanyInfo (SP CostToTheCompanySingleEmployee): the rows of the employee and month, null when there are none.</summary>
    public async Task<List<CostLine>?> CostLinesAsync(string domain, string companyCode, string employeeCode, string incomeYear, int month, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("CostToTheCompanySingleEmployee", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@emp_code", employeeCode);
        cmd.Parameters.AddWithValue("@income_yr", incomeYear);
        cmd.Parameters.AddWithValue("@mon_mm", month);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<CostLine>();
        while (await r.ReadAsync(ct))
        {
            var date = r.GetOrdinal("print_date");
            list.Add(new CostLine(Txt(r, "cname"), Txt(r, "mon_name"), r.IsDBNull(date) ? DateTime.MinValue : r.GetDateTime(date), Txt(r, "comp_name"), Dec(r, "total"), Txt(r, "bank_name"), Txt(r, "bank_branch"), Txt(r, "bank_acc")));
        }
        return list.Count == 0 ? null : list;
    }

    /// <summary>The component text: only what is before the first "*" (the legacy kept notes after it out of the report).</summary>
    public static string CostComponentText(string componentName) => componentName.Split('*')[0];

    /// <summary>A bank value of the transfer table. A blank value (the legacy printed an empty cell, which a tagged PDF cannot hold) is shown as a dash.</summary>
    private static string BankText(string value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    /// <summary>
    /// The reimbursement of one employee for a month of an income year: the document, or the legacy answer "sorry" when there is none. A missing employee row fails as the legacy (NullReference).
    /// The amount in words is made from the total as the legacy text <c>Convert.ToString(total)</c> (the decimal scale of the database is kept, so "1500.500000" reads its fraction as 500000).
    /// </summary>
    public async Task<(ReportDocument? Document, string? Message)> CostToTheCompanyAsync(string domain, string companyCode, string employeeCode, string incomeYear, int month, string? logoUrl, byte[]? logoBytes, CancellationToken ct)
    {
        var lines = await CostLinesAsync(domain, companyCode, employeeCode, incomeYear, month, ct);
        if (lines is null) return (null, CostNotAvailable);
        var employee = await EmployeeDetailsAsync(domain, companyCode, employeeCode, ct) ?? throw new NullReferenceException("Object reference not set to an instance of an object.");
        var first = lines[0];
        var total = lines.Sum(l => l.Amount);

        var blocks = new List<DocBlock>
        {
            new DocLogoHeader(first.CompanyName, ["Reimbursement of Expense Claims", first.MonthName], logoUrl, logoBytes),
            new DocMessage("Date: " + first.PrintDate.ToString("MMMM dd,yyyy", Us), Right: true),
            new DocInfo(
            [
                ("Employee Code", employeeCode, "Employee Name", employee.EmployeeName),
                ("Designation", employee.EmployeeDesignation, "Joining Date", employee.JoinDate.ToString("MMMM dd,yyyy", Us)),
                ("TIN", employee.TIN, null, null),
            ], "Employee information"),
            new DocHeading("Component-Wise breakdown"),
            new DocGrid("Component-wise breakdown", ["SL", "Description", "BDT"], [false, false, true],
                lines.Select((l, i) => (IReadOnlyList<string>)[(i + 1).ToString(CultureInfo.InvariantCulture), CostComponentText(l.ComponentName), Money(l.Amount)]).ToList(),
                [new DocCell("Total:", 2), new DocCell(Money(total))], RowHeader: 1, Widths: [0.5f, 4f, 1.5f]),
            new DocInfo([("Net Payable", Money(total), null, null)], "Net payable"),
            new DocMessage("[In words:" + InWords.English(total.ToString(CultureInfo.InvariantCulture)) + " ]"),
            new DocGrid("Bank transfer", ["Bank Name", "Branch Name", "Bank Acc. No.", "Amount Transfered.BDT"], [false, false, false, true],
                [[BankText(first.BankName), BankText(first.BankBranch), BankText(first.BankAccount), Money(total)]], null, RowHeader: -1, Widths: [2f, 2f, 2f, 1.5f]),
            new DocMessage("[Software generated Pay Slip-Signature is not required]"),
            new DocMessage("Created using BCSHRS"),
            new DocMessage("Processed by BCS", Right: true),
        };
        return (new ReportDocument($"Cost to the Company {first.MonthName} - {employee.EmployeeName}", first.CompanyName, "Reimbursement of Expense Claims", blocks), null);
    }

    /// <summary>The report or, instead of it, the legacy answer as a page of its own (the scope print).</summary>
    public async Task<ReportDocument> CostToTheCompanyPageAsync(string domain, string companyCode, string employeeCode, string incomeYear, int month, string? logoUrl, byte[]? logoBytes, CancellationToken ct)
    {
        var (doc, message) = await CostToTheCompanyAsync(domain, companyCode, employeeCode, incomeYear, month, logoUrl, logoBytes, ct);
        return doc ?? new ReportDocument("Cost to the Company " + MonthName(month), "BCSHRS", "Reimbursement of Expense Claims", [new DocMessage(message ?? "")]);
    }
}
