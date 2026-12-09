using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

/// <summary>One row of sp_GetPreviousOtherIncome: what was paid / deducted besides the monthly salary ("Salary/1") before the month.</summary>
public record PreviousOtherIncome(string PayReference, decimal TotalTaxable, decimal TaxDeduction, decimal ExchangeRate);

/// <summary>
/// Step 7.5 / A5: the Monthly Tax Computation — member (MonthlyTaxComputation2), admin single (MonthlyTaxComputation1) and the admin "Print" (PrintTaxComputationMonthly). All three call the same builder in the
/// legacy, ReportManager.CreateResponsiveMonthlyTaxComputation (the "_backup" copy is not used); only <c>isMember</c> differs (the member sees "awaiting for final approval" for the company's current month).
/// Values the legacy computed but never printed (the investment limit, the rebate, the monthly average, the total income) are not computed again.
/// </summary>
public partial class MemberReportService
{
    public const string NoTaxMonthlyPermission = "Sorry, You have not enough permission to read monthly tax computation data.";
    public const string NoTaxMonthlyAccess = "You don't have access to view your monthly tax computation report. Please contact your HR or payroll contact point at BCS.";
    public static string TaxMonthlyNotAvailable(string monthName, string incomeYear) => "Sorry, Tax computation for the month of " + monthName + " for the income year " + incomeYear + " is not available in the system.";

    // ---- loaders (TaxComputationDB) ------------------------------------------------------------------------------------------------------------------------
    /// <summary>TaxComputationDB.GetListMonthly (SP sp_GetListMonthly): the salary components of the month; null when there are no rows (the report then says it is not available).</summary>
    public async Task<List<IncomeLine>?> IncomeLinesMonthlyAsync(string domain, string companyCode, string employeeCode, string incomeYear, string monthName, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetListMonthly", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@incomeYear", incomeYear);
        cmd.Parameters.AddWithValue("@monthName", monthName);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<IncomeLine>();
        while (await r.ReadAsync(ct)) list.Add(new IncomeLine(Txt(r, "comp_code"), Txt(r, "comp_name"), Dec(r, "cash_amt"), Dec(r, "exemp"), Dec(r, "add_amt"), Dec(r, "total"), Dec(r, "taxable")));
        return list.Count == 0 ? null : list;
    }

    /// <summary>TaxComputationDB.GetPreviousOthersIncome (SP sp_GetPreviousOtherIncome); null when there are no rows (the legacy then failed on the loop: NullReference).</summary>
    public async Task<List<PreviousOtherIncome>?> PreviousOthersIncomeAsync(string domain, string companyCode, string employeeCode, string incomeYear, string monthName, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetPreviousOtherIncome", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@incomeYear", incomeYear);
        cmd.Parameters.AddWithValue("@monthName", monthName);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<PreviousOtherIncome>();
        while (await r.ReadAsync(ct)) list.Add(new PreviousOtherIncome(Txt(r, "payref"), Dec(r, "total_taxable"), Dec(r, "ded_tax"), Dec(r, "exch_rate")));
        return list.Count == 0 ? null : list;
    }

    // ---- the arithmetic (pure) -----------------------------------------------------------------------------------------------------------------------------
    /// <summary>The cap of the exemption of the MONTHLY builder: 500,000 from the month 2025-06 on, else 450,000 (the yearly builder switches by income year).</summary>
    public static int MonthlyMaxExemption(int endMonth) => endMonth >= 202506 ? 500000 : 450000;

    /// <summary>The printed "Less:Allowable Exemption" line: none before the income year 2022 (the legacy printed nothing for months before June 2025 of older years), 450,000 until 2025-05, 500,000 from 2025-06.</summary>
    public static string? MonthlyExemptionLabel(int taxYear, int endMonth) =>
        taxYear >= 2022 && endMonth < 202506 ? "Less:Allowable Exemption (1/3 of Total Income or 450,000 whichever is lower)"
        : endMonth >= 202506 ? "Less:Allowable Exemption (1/3 of Total Income or 500,000 whichever is lower)"
        : null;

    /// <summary>"Tax already deducted" as the monthly builder prints it: before the month + the month + the refunds, rounded.</summary>
    public static decimal MonthlyAlreadyDeducted(decimal prevTaxDeduction, decimal taxRefund, decimal dca, decimal sat, decimal deductionOfTheMonth) =>
        R((prevTaxDeduction - taxRefund - dca - sat) + deductionOfTheMonth + taxRefund + dca + sat);

    // ---- the report ----------------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// The monthly tax computation of one employee: the document or the legacy message (awaiting final approval / more months back than allowed / not available). <paramref name="admin"/> = isMember false.
    /// </summary>
    public async Task<(ReportDocument? Document, string? Message)> MonthlyTaxAsync(MemberContext who, CompanyInformationModel company, string incomeYear, int month, CancellationToken ct, bool admin = false)
    {
        var domain = who.Domain;
        var companyCode = who.CompanyCode;
        var employeeCode = who.EmployeeCode;
        var monthName = MonthName(month);
        var parts = incomeYear.Split('-');
        var calculationYear = CalculationYear(incomeYear, month);
        var taxYear = Convert.ToInt32(parts[0], CultureInfo.InvariantCulture);
        var startMonth = taxYear * 100 + 7;
        var endMonth = calculationYear * 100 + month;
        var maxExemption = MonthlyMaxExemption(endMonth);
        var npe = () => new NullReferenceException("Object reference not set to an instance of an object.");

        if (await MonthGateAsync(who, company, monthName, calculationYear, month, ct, admin) is { } gate) return (null, gate);

        var employee = await EmployeeDetailsAsync(domain, companyCode, employeeCode, ct);
        var lines = await IncomeLinesMonthlyAsync(domain, companyCode, employeeCode, incomeYear, monthName, ct);
        if (lines is null) return (null, TaxMonthlyNotAvailable(monthName, incomeYear));
        if (employee is null) throw npe();

        var giz = companyCode.ToUpperInvariant() == "GIZ";
        var bcshrs3 = domain == "BCSHRS3";
        var totalTaxableIncome = lines.Sum(l => l.Taxable);

        var others = await PreviousOthersIncomeAsync(domain, companyCode, employeeCode, incomeYear, monthName, ct) ?? throw npe();
        decimal deductionAmount = 0, deductionOfTheMonth = 0;
        foreach (var o in others)
        {
            if (o.PayReference != "Salary/1") deductionAmount += o.TotalTaxable;
            deductionOfTheMonth += o.TaxDeduction * o.ExchangeRate;
        }
        var previous = await PreviousIncomeAsync(domain, companyCode, employeeCode, incomeYear, monthName, ct, withDca: bcshrs3);

        decimal othersIncome = 0, totalPreviousTaxable = 0, exemption = 0;
        TaxOption? option = null;
        List<SlabResult> results = [];
        if (previous is not null)
        {
            totalPreviousTaxable = previous.PreviousTaxable - deductionAmount;
            othersIncome = await OtherIncomeAsync(domain, companyCode, employeeCode, incomeYear, ct);
            totalTaxableIncome += othersIncome + previous.FutureTaxable + previous.PreviousTaxable - deductionAmount;
            option = await TaxOptionAsync(domain, incomeYear, ct) ?? throw npe();

            List<TaxSlabRow> slabs;
            var residentLayout = false;
            if (employee.ResidentStatus == "Resident" || (employee.ResidentStatus != "Resident" && employee.Bangladeshi == "YES" && option.BangNonresEqRes == "YES"))
            {
                slabs = await TaxSlabsAsync(domain, incomeYear, employee.TaxSlabType != 0 ? employee.TaxSlabType : employee.Gender == "Female" ? 1 : 2, ct);
                residentLayout = true;
            }
            else slabs = await TaxSlabsAsync(domain, incomeYear, 3, ct);

            exemption = TaxExemption(totalTaxableIncome, taxYear, 0, maxExemption);                       // the exemption the slabs are made from
            results = TaxSlabResults(slabs, totalTaxableIncome - exemption, residentLayout, giz, newRules: true);
        }

        // ---- the page --------------------------------------------------------------------------------------------------------------------------------------
        var blocks = new List<DocBlock>();
        blocks.Add(new DocTitle("Income Tax Computation for the month of " + monthName));
        blocks.Add(new DocInfo(
        [
            ("Employee ID", employee.EmployeeCode, "Employee Name", employee.EmployeeName),
            ("Designation", employee.EmployeeDesignation.Split(':')[0], "Joining Date", employee.JoinDate.ToString("dd MMM,yyyy", Us)),
            ("Company Name", employee.CompanyName, "E-TIN", employee.TIN),
            ("Income Year", incomeYear, null, null),
        ], "Employee information"));
        blocks.Add(new DocHeading("1) Salary Breakdown for the month " + monthName + ":"));

        decimal totalCash = 0, totalTaxable = 0;
        var bdt = employee.Currency == "BDT";
        foreach (var l in lines)
        {
            totalCash += bdt && !giz ? R(l.Cash) : l.Cash;
            totalTaxable += bdt && !giz ? R(l.Taxable) : l.Taxable;
        }
        var salaryRows = lines.Select((l, i) => (IReadOnlyList<string>)[(i + 1).ToString(CultureInfo.InvariantCulture), l.Name, Money(l.Cash), Money(l.Exemption), Money(l.AddAmount), Money(l.Taxable)]).ToList();
        var salaryHeaders = new[] { "SL", "Salary Component", "Salary Income BDT", "Allowable Exemption BDT", "Add. for noncash benefit BDT", "Taxable Income BDT" };
        bool[] salaryRight = [false, false, true, true, true, true];
        float[] salaryWidths = [0.45f, 2.4f, 1.4f, 1.4f, 1.5f, 1.4f];

        if (previous is null)
        {
            // no previous-income row: the legacy closed the table here, without a total row and without any computation
            blocks.Add(new DocGrid("Salary breakdown", salaryHeaders, salaryRight, salaryRows, null, RowHeader: 1, Widths: salaryWidths));
        }
        else
        {
            blocks.Add(new DocGrid("Salary breakdown", salaryHeaders, salaryRight, salaryRows,
                [new DocCell("Total:", 2), new DocCell(Money(totalCash)), new DocCell(Money(totalTaxable), 3)], RowHeader: 1, Widths: salaryWidths));

            // the exemption that is printed: from the rounded component total + the salary before and after the month (without other income); with the cap of the month
            exemption = TaxExemption(totalTaxable + totalPreviousTaxable + previous.FutureTaxable, taxYear, exemption, maxExemption);
            var totalIncome = totalTaxable + totalPreviousTaxable + previous.FutureTaxable;
            var top = new List<DocAmount>
            {
                new("2) Salary prior to " + monthName + ":", Money(totalPreviousTaxable), Bold: true),
                new("3) Salary expected for the rest of the year(assumed with the rate of this month):", Money(previous.FutureTaxable), Bold: true),
                new("4) Income from others(if any):", Money(othersIncome), Bold: true),
                new("5) Total  Income BDT:", Money(totalIncome), Bold: true),
            };
            if (MonthlyExemptionLabel(taxYear, endMonth) is { } exemptionLabel) top.Add(new(exemptionLabel, Money(exemption)));
            top.Add(new("6) Total Taxable Income BDT:", Money(totalIncome - exemption), Bold: true));
            blocks.Add(new DocAmounts(top, "Total income and taxable income"));

            blocks.Add(new DocHeading("7) Calculation of Tax Liability:"));
            decimal totalT = 0, totaltax = 0;
            foreach (var s in results)
            {
                totalT += giz ? s.TaxableIncome : R(s.TaxableIncome);
                totaltax += R(s.Tax);
            }
            blocks.Add(new DocGrid("Calculation of tax liability",
                ["SL", "Tax Slab", "Taxable Income", "Calculated Tax BDT"], [false, false, true, true],
                results.Select((s, i) => (IReadOnlyList<string>)[(i + 1).ToString(CultureInfo.InvariantCulture), s.Description, Money(s.TaxableIncome), Money(s.Tax)]).ToList(),
                [new DocCell("Total:", 2), new DocCell(Money(totalT)), new DocCell(Money(totaltax))], RowHeader: 1, Widths: [0.5f, 3.5f, 2f, 2f]));

            blocks.Add(new DocHeading("8) Eligible investment limit for maximum tax rebate is BDT. " + Money(R(totalT * 0.2m)), Bold: true));
            blocks.Add(new DocHeading("9) Calculation of tax credit on allowable Investment:", Bold: true));
            var x = totalT * 0.03m;
            var y = previous.Investment * 0.15m;
            const decimal z = 1000000m;
            var min = x < y ? (x < z ? x : z) : (y < z ? y : z);
            blocks.Add(new DocAmounts(
            [
                new("a) Tax credit @3% on taxable income", Money(R(x)), Indent: 1),
                new("b) 15% of actual allowable investment[Actual investment BDT." + Money(R(previous.Investment)) + "]", Money(R(y)), Indent: 1),
                new("c) Maximum credit", Money(R(z)), Indent: 1),
                new("d) Tax Credit Allowed (whichever is lower)", "(" + Money(R(min)) + "  )", Indent: 1, Underline: true),
            ], "Tax credit on allowable investment"));

            var minimumTax = await MinimumTaxAsync(domain, incomeYear, string.IsNullOrEmpty(employee.TaxArea) ? "Dhk & Ctg" : employee.TaxArea, ct);
            decimal tax = 0;
            if (totaltax > 0)
            {
                var rate = minimumTax ?? throw npe();                                                      // no minimum-tax row and tax due: the legacy failed
                tax = rate > totaltax - min ? rate : totaltax - min;
            }
            var alreadyDeducted = MonthlyAlreadyDeducted(previous.PrevTaxDeduction, previous.TaxRefund, previous.TaxRefundDca, previous.TaxRefundSat, deductionOfTheMonth);
            tax = R(tax);

            blocks.Add(new DocAmounts([new("10) Net tax Payable", Money(tax), Bold: true)], "Net tax payable"));
            blocks.Add(new DocHeading("11) Tax already deducted :", Bold: true));
            var deducted = new List<DocAmount>
            {
                new("Tax already deducted prior to  " + monthName, Money(previous.PrevTaxDeduction - previous.TaxRefund - previous.TaxRefundDca - previous.TaxRefundSat), Indent: 1),
                new("Tax deduction for the month of " + monthName, Money(Math.Abs(deductionOfTheMonth)), Indent: 1),
                new("Tax refund from last year  /AIT/Adjustment", Money(previous.TaxRefund), Indent: 1),
            };
            if (bcshrs3)
            {
                deducted.Add(new("Recognition Award Tax", Money(previous.TaxRefundDca), Indent: 1));
                deducted.Add(new("Service Award/ Daycare Reim. Tax", Money(previous.TaxRefundSat), Indent: 1));
            }
            deducted.Add(new("Total tax already deducted", "(" + Money(Math.Abs(alreadyDeducted)) + " )", Underline: true, LabelVisible: false));
            blocks.Add(new DocAmounts(deducted, "Tax already deducted"));
            blocks.Add(new DocAmounts([new("12) Tax due for deduction BDT:", Money(R(tax - alreadyDeducted)), Bold: true)], "Tax due for deduction"));

            if (bcshrs3)
            {
                blocks.Add(new DocRule());
                var deductions = await EmployeeTaxDeductionsAsync(domain, companyCode, employeeCode, startMonth, endMonth, ct);
                blocks.Add(new DocGrid("Monthly tax deductions", ["Monthly Tax Deductions", "Amount(BDT)"], [false, true], DeductionRows(deductions),
                    [new DocCell("Total:"), new DocCell(Money(deductions.Sum(d => d.Amount)))], RowHeader: 0, Widths: [3f, 2f]));
            }
        }

        var title = $"Income Tax Computation {monthName} {calculationYear} - {employee.EmployeeName}";
        return (new ReportDocument(title, employee.CompanyName, "Monthly Tax Computation", blocks), null);
    }

    /// <summary>The report or, instead of it, the legacy message as a page of its own (the scope print).</summary>
    public async Task<ReportDocument> MonthlyTaxPageAsync(MemberContext who, CompanyInformationModel company, string incomeYear, int month, CancellationToken ct, bool admin = false)
    {
        var (doc, message) = await MonthlyTaxAsync(who, company, incomeYear, month, ct, admin);
        return doc ?? new ReportDocument("Income Tax Computation " + MonthName(month) + " " + incomeYear, "BCSHRS", "Monthly Tax Computation", [new DocMessage(message ?? "")]);
    }
}
