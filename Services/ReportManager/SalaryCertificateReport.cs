using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

/// <summary>The certificate row of the employee and income year (SP user_SelectSalaryCertificateSingleItem): the income and assessment year printed in the heading.</summary>
public record SalaryCertificateItem(string IncomeYear, string AssessYear);

/// <summary>A salary component of the income year (SP user_SelectSalaryComponentListForSalaryCertificate): paid amount in the pay currency and the non-cash (added) amount.</summary>
public record CertificateComponent(string Name, string Code, decimal Cash, decimal NonCash);

/// <summary>A tax challan of the employee (SP user_SelectTaxChallanDetailsListForSalaryCertificate): the challan total and the part that belongs to this employee.</summary>
public record TaxChallanLine(string ChallanNo, DateTime ChallanDate, decimal Amount, decimal TotalAmount, string Bank, string Branch);

/// <summary>
/// Step 7.6 / A6: the Salary Certificate ("Certificate of Deduction of Tax against Salary") — member (SalaryCertificate2), admin single (SalaryCertificate1) and the admin "Print" (PrintSalaryCertificate).
/// All three call ReportManager.CreateResponsiveSalaryCertificate (the HSBC variants and the older CreateSalaryCertificate are not used by these pages). The certificate texts para1..para4 and the certifier
/// that the SP returns are never printed by this builder, so they are not loaded.
/// </summary>
public partial class MemberReportService
{
    /// <summary>The legacy ToString("N") of the particulars and the investment: "0.00", "5.00", "1,234.00" (no zero padding; the Money format pads it).</summary>
    private static string MoneyN(decimal x) => x.ToString("#,##0.00", Us);

    public const string NoSalaryCertificatePermission = "Sorry, You have not enough permission to read salary certificate data.";
    public const string NoSalaryCertificateAccess = "You don't have access to view your salary certificate. Please contact your HR or payroll contact point at BCS.";
    public static string SalaryCertificateNotAvailable(string incomeYear) => "Sorry, Salary Certificate for the income year " + incomeYear + " is not available in the system.";

    // ---- loaders (SalaryComponentDB) -----------------------------------------------------------------------------------------------------------------------
    /// <summary>GetSalaryCertificateItem: the first row; null when the employee has no certificate for the income year (the legacy then said "not available").</summary>
    public async Task<SalaryCertificateItem?> SalaryCertificateItemAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectSalaryCertificateSingleItem", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@employee_code", employeeCode);
        cmd.Parameters.AddWithValue("@fiscal_year", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new SalaryCertificateItem(Txt(r, "income_yr"), Txt(r, "assess_yr")) : null;
    }

    /// <summary>GetListForSalaryCertificate: every component of the income year (an empty list when there are none).</summary>
    public async Task<List<CertificateComponent>> CertificateComponentsAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectSalaryComponentListForSalaryCertificate", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@income_yr", incomeYear);
        cmd.Parameters.AddWithValue("@emp_code", employeeCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<CertificateComponent>();
        while (await r.ReadAsync(ct)) list.Add(new CertificateComponent(Txt(r, "comp_name"), Txt(r, "comp_code"), Dec(r, "cashamt_currcy"), Dec(r, "noncash_amt")));
        return list;
    }

    /// <summary>GetListForTaxChallanDetails: the challans of the employee in the income year, by date (an empty list when there are none).</summary>
    public async Task<List<TaxChallanLine>> TaxChallansAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectTaxChallanDetailsListForSalaryCertificate", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@employee_code", employeeCode);
        cmd.Parameters.AddWithValue("@income_yr", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TaxChallanLine>();
        while (await r.ReadAsync(ct))
        {
            var date = r.GetOrdinal("challan_date");
            list.Add(new TaxChallanLine(Txt(r, "challan_no"), r.IsDBNull(date) ? DateTime.MinValue : r.GetDateTime(date), Dec(r, "amount"), Dec(r, "total_amt"), Txt(r, "bank"), Txt(r, "branch")));
        }
        return list;
    }

    // ---- the text rules (pure) ------------------------------------------------------------------------------------------------------------------------------
    /// <summary>What the legacy printed for a non-cash component: "free accomodation." for House Rent, "car for official usage." for the transport components, else the component name.</summary>
    public static string NonCashText(string componentName) => componentName switch
    {
        "House Rent" => "free accomodation.",
        "Deemed income for transport facility" or "Conveyance Allowance" => "car for official usage.",
        _ => componentName,
    };

    // ---- the report ----------------------------------------------------------------------------------------------------------------------------------------
    /// <summary>The salary certificate of one employee for an income year: the document, or the legacy "not available" message.</summary>
    public async Task<(ReportDocument? Document, string? Message)> SalaryCertificateAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct)
    {
        var item = await SalaryCertificateItemAsync(domain, companyCode, employeeCode, incomeYear, ct);
        if (item is null) return (null, SalaryCertificateNotAvailable(incomeYear));
        var employee = await EmployeeDetailsAsync(domain, companyCode, employeeCode, ct) ?? throw new NullReferenceException("Object reference not set to an instance of an object.");
        var components = await CertificateComponentsAsync(domain, companyCode, employeeCode, incomeYear, ct);
        var challans = await TaxChallansAsync(domain, companyCode, employeeCode, incomeYear, ct);

        var blocks = new List<DocBlock>
        {
            new DocTitle("Certificate of Deduction of Tax against Salary", Lines: ["Income Year:" + item.IncomeYear, "Assessment Year:" + item.AssessYear]),
            new DocHeading("Particulars of the employee from whom the deduction of tax is made:", Bold: true),
            new DocInfo(
            [
                ("Employee Code", employee.EmployeeCode, "Employee Name", employee.EmployeeName),
                ("Designation", employee.EmployeeDesignation.Split(':')[0], "TIN", employee.TIN),
            ], "Employee information"),
        };

        // the salary: only the components with an amount above 0
        var paid = components.Where(c => c.Cash > 0).ToList();
        blocks.Add(new DocGrid("Particulars of salaries", ["Particulars of Salaries", "Total Amount/" + employee.Currency], [false, true],
            paid.Select(c => (IReadOnlyList<string>)[c.Name, MoneyN(c.Cash)]).ToList(),
            [new DocCell("Total Payment"), new DocCell(MoneyN(paid.Sum(c => c.Cash)))], RowHeader: 0, Widths: [3f, 1f]));

        // the investment is the one of the month June (the legacy asked sp_GetPreviousIncome for "June")
        var previous = await PreviousIncomeAsync(domain, companyCode, employeeCode, incomeYear, "June", ct);
        var other = components.Where(c => c.NonCash > 0)
            .Select(c => (IReadOnlyList<string>)["In addition to above salary,calculated taxable income  considered for company provided " + NonCashText(c.Name), MoneyN(c.NonCash)]).ToList();
        other.Add(["Actual Investment considered for computation of tax rebate", MoneyN(previous?.Investment ?? 0)]);
        blocks.Add(new DocHeading("Other relevant information relation to computation of taxable income and tax rebate:", Bold: true));
        blocks.Add(new DocGrid("Other relevant information", ["Information", "Amount"], [false, true], other, null, RowHeader: 0, Widths: [4f, 1f]));

        // the challans; the legacy "Remarks" column was always empty (an empty cell cannot be tagged in a PDF), so it is not printed
        blocks.Add(new DocHeading("Payment of deducted tax to the credit of the Government (BDT):", Bold: true));
        var totalChallan = challans.Sum(c => c.Amount);
        blocks.Add(new DocGrid("Challans", ["SL", "Challan No.", "Challan Date", "Bank Name", "Total Amount in the Challan", "Amount relating  to this certificate"], [false, false, false, false, true, true],
            challans.Select((c, i) => (IReadOnlyList<string>)[(i + 1).ToString(CultureInfo.InvariantCulture), c.ChallanNo, c.ChallanDate.ToString("MMM dd,yyyy", Us), c.Bank + ", " + c.Branch, Money(c.TotalAmount), Money(c.Amount)]).ToList(),
            [new DocCell("Total:", 5), new DocCell(Money(totalChallan))], RowHeader: 0, Widths: [0.4f, 1.1f, 1.1f, 2f, 1.3f, 1.3f]));
        blocks.Add(new DocMessage("In Word: Taka " + InWords.English(totalChallan.ToString("0.##", Us)) + " Only"));
        blocks.Add(new DocMessage("Certified that the information given above is correct and complete."));
        blocks.Add(new DocSpace(3));
        blocks.Add(new DocMessage("Authorized Signatory"));

        return (new ReportDocument($"Salary Certificate {incomeYear} - {employee.EmployeeName}", employee.CompanyName, "Salary Certificate", blocks), null);
    }

    /// <summary>The certificate or, instead of it, the legacy message as a page of its own (the scope print).</summary>
    public async Task<ReportDocument> SalaryCertificatePageAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct)
    {
        var (doc, message) = await SalaryCertificateAsync(domain, companyCode, employeeCode, incomeYear, ct);
        return doc ?? new ReportDocument("Salary Certificate " + incomeYear, "BCSHRS", "Salary Certificate", [new DocMessage(message ?? "")]);
    }
}
