using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

/// <summary>A salary component of the tax computation (SP user_SelectIncomeCalculationList).</summary>
public record IncomeLine(string Code, string Name, decimal Cash, decimal Exemption, decimal AddAmount, decimal Total, decimal Taxable);

/// <summary>The tax options of an income year (SP sp_getOption).</summary>
public record TaxOption(decimal MaxPct, decimal MaxAmt, decimal MaxShareAmt, string PfInvestmentLimit, string InvestmentLimitInTotalIncome, decimal TaxCreditRate, string BangNonresEqRes,
    decimal DirectorMinimumTax, decimal EmployeeMinimumTax);

/// <summary>A monthly tax deduction line (SP GetEmployeeTaxDeductions, company database BCSHRS3 only).</summary>
public record MonthlyTaxDeduction(string Item, string MonthName, int CalculationYear, decimal Amount);

/// <summary>
/// Step 7.4 / A4: the Yearly Tax Computation — member (TaxComputationYearly2) and admin (TaxComputationYearly1, its list and its Print). Legacy: ReportManager.CreateResponsiveTaxComputationYearly (income years
/// from 2022) and CreateResponsiveTaxComputationYearly_before_2022_2023 (older years, ONLY the admin single page chooses it; the member page, the admin list and the admin Print always use the first one),
/// TaxComputationManager / TaxComputationDB. Values the legacy computed but never printed (challan total, minimum slab number, average ...) are not computed again.
/// </summary>
public partial class MemberReportService
{
    public const string NoTaxYearlyPermission = "Sorry, You have not enough permission to read yearly tax computation data.";
    public const string NoTaxYearlyAccess = "You don't have access to view your yearly tax computation report. Please contact your HR or payroll contact point at BCS.";
    public static string TaxYearlyNotAvailable(string incomeYear) => "Sorry, Tax computation for the income year " + incomeYear + " is not available in the system.";
    public static string TaxYearlyNotActive(string incomeYear, string lastYear) => "Tax computation for the income year " + incomeYear + " will only be activated after processing of June " + lastYear + " Payroll.";

    // ---- loaders (TaxComputationDB) ------------------------------------------------------------------------------------------------------------------------
    private async Task<T?> FirstAsync<T>(string domain, string sp, Action<SqlCommand> prepare, Func<SqlDataReader, T> map, CancellationToken ct) where T : class
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sp, conn) { CommandType = CommandType.StoredProcedure };
        prepare(cmd);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? map(r) : null;
    }

    private async Task<decimal> ScalarAsync(string domain, string sp, Action<SqlCommand> prepare, string column, CancellationToken ct, bool nullIsError = false) =>
        await FirstAsync(domain, sp, prepare, r =>
        {
            if (r.IsDBNull(r.GetOrdinal(column)))
            {
                // the legacy Convert.ToDecimal(DBNull) threw, so its tax report failed: nullIsError gives the same failure
                if (nullIsError) throw new InvalidCastException("Invalid cast from 'System.DBNull' to 'Decimal'.");
                return (object)0m;
            }
            return (object)Convert.ToDecimal(r[column], CultureInfo.InvariantCulture);     // any numeric column type (Convert, as the legacy)
        }, ct) is decimal d ? d : 0m;                                                  // no row: 0 (the legacy too)

    private async Task<List<TaxSlabRow>> SlabListAsync(string domain, string sp, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sp, conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@incomeYear", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TaxSlabRow>();
        while (await r.ReadAsync(ct)) list.Add(new TaxSlabRow(Dec(r, "slab"), Dec(r, "rate")));
        return list;
    }

    /// <summary>user_SelectIncomeCalculationList: the salary components of the income year; null when there are no rows (the report then says it is not available).</summary>
    public async Task<List<IncomeLine>?> IncomeLinesAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectIncomeCalculationList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@emp_code", employeeCode);
        cmd.Parameters.AddWithValue("@income_year", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<IncomeLine>();
        while (await r.ReadAsync(ct)) list.Add(new IncomeLine(Txt(r, "comp_code"), Txt(r, "comp_name"), Dec(r, "cash_amt"), Dec(r, "exemp"), Dec(r, "add_amt"), Dec(r, "total"), Dec(r, "taxable")));
        return list.Count == 0 ? null : list;
    }

    public Task<decimal> OtherIncomeAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct) =>
        ScalarAsync(domain, "sp_getOtherIncome", c => { c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@empCode", employeeCode); c.Parameters.AddWithValue("@incomeYear", incomeYear); }, "others_income", ct);

    public Task<TaxOption?> TaxOptionAsync(string domain, string incomeYear, CancellationToken ct) =>
        FirstAsync(domain, "sp_getOption", c => c.Parameters.AddWithValue("@incomeYear", incomeYear),
            r => new TaxOption(Dec(r, "max_pct"), Dec(r, "max_amt"), Dec(r, "max_share_amt"), Txt(r, "PF_in_invst_limit_calc"), Txt(r, "invst_limit_on_total_income"), Dec(r, "tax_credit_rate"),
                Txt(r, "bang_nonres_eq_res"), Dec(r, "dir_min_tax"), Dec(r, "emp_min_tax")), ct);

    public Task<decimal> TotalCashAmountAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct) =>
        ScalarAsync(domain, "sp_getTotalCashAmount", c => { c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@empCode", employeeCode); c.Parameters.AddWithValue("@incomeYear", incomeYear); }, "total_cash", ct);

    public Task<decimal> TotalInvestmentAsync(string domain, string companyCode, string employeeCode, CancellationToken ct) =>
        ScalarAsync(domain, "sp_getTotalInvestment", c => { c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@empCode", employeeCode); }, "invest", ct);

    public Task<decimal> EmployeeInvestmentTotalAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct) =>
        ScalarAsync(domain, "sp_GetEmpEnvstTotal", c => { c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@empCode", employeeCode); c.Parameters.AddWithValue("@incomeYear", incomeYear); }, "invest", ct);

    public Task<decimal> TaxDeductionAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct) =>
        ScalarAsync(domain, "sp_GetTaxDeduction", c => { c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@empCode", employeeCode); c.Parameters.AddWithValue("@incomeYear", incomeYear); }, "invest", ct);

    public Task<decimal> TaxRefundAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct) =>
        ScalarAsync(domain, "sp_GetTaxRefund", c =>
        {
            c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@empCode", employeeCode); c.Parameters.AddWithValue("@incomeYear", incomeYear);
            c.Parameters.AddWithValue("@ref", "Adjustment of Tax Refund");
        }, "invest", ct, nullIsError: true);

    public async Task<int> TaxReturnAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct) =>
        Convert.ToInt32(await ScalarAsync(domain, "sp_GetTaxReturn", c => { c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@empCode", employeeCode); c.Parameters.AddWithValue("@incomeYear", incomeYear); }, "invest", ct));

    /// <summary>sp_GetInvestmentSlabs: null when the income year has none (the legacy then uses the slabs on taxable income).</summary>
    public async Task<List<TaxSlabRow>?> InvestmentSlabsAsync(string domain, string incomeYear, CancellationToken ct)
    {
        var list = await SlabListAsync(domain, "sp_GetInvestmentSlabs", incomeYear, ct);
        return list.Count == 0 ? null : list;
    }

    public Task<List<TaxSlabRow>> InvestmentSlabsOnTaxableIncomeAsync(string domain, string incomeYear, CancellationToken ct) => SlabListAsync(domain, "sp_GetInvestmentSlabsonTaxableIncome", incomeYear, ct);
    public Task<List<TaxSlabRow>> TaxSlabsResidentAsync(string domain, string incomeYear, CancellationToken ct) => SlabListAsync(domain, "sp_GetTaxSlabForResident", incomeYear, ct);
    public Task<List<TaxSlabRow>> TaxSlabsWomanAsync(string domain, string incomeYear, CancellationToken ct) => SlabListAsync(domain, "sp_GetTaxSlabForWoman", incomeYear, ct);
    public Task<List<TaxSlabRow>> TaxSlabsNonResidentAsync(string domain, string incomeYear, CancellationToken ct) => SlabListAsync(domain, "sp_GetTaxSlabForNonResident", incomeYear, ct);

    /// <summary>sp_GetTaxSlabForMinimumTax: the minimum tax (the SP's <c>rate</c> column) of the income year and tax area; null when there is none.</summary>
    public async Task<decimal?> MinimumTaxAsync(string domain, string incomeYear, string taxArea, CancellationToken ct) =>
        await FirstAsync(domain, "sp_GetTaxSlabForMinimumTax", c => { c.Parameters.AddWithValue("@incomeYear", incomeYear); c.Parameters.AddWithValue("@taxArea", taxArea); }, r => (object)Dec(r, "rate"), ct) is decimal d ? d : null;

    /// <summary>PFDB.GetEmployeeTaxDeductions (SP GetEmployeeTaxDeductions): the monthly tax deductions between two absolute months; an empty list when there are none.</summary>
    public async Task<List<MonthlyTaxDeduction>> EmployeeTaxDeductionsAsync(string domain, string companyCode, string employeeCode, int startMonth, int endMonth, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetEmployeeTaxDeductions", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@startMonth", startMonth);
        cmd.Parameters.AddWithValue("@endMonth", endMonth);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<MonthlyTaxDeduction>();
        while (await r.ReadAsync(ct)) list.Add(new MonthlyTaxDeduction(Txt(r, "item"), Txt(r, "mon_name"), Convert.ToInt32(Dec(r, "cal_yr")), Dec(r, "ded_amt")));
        return list;
    }

    // ---- the arithmetic (pure: the tests run it without a database) ------------------------------------------------------------------------------------------
    private static decimal R(decimal x) => decimal.Round(x);                                  // banker's rounding, as the legacy decimal.Round

    /// <summary>The allowable exemption of the new builder: 1/3 of the amount, at most 450,000 (500,000 from 2024); none before 2022. A non-positive amount keeps <paramref name="current"/> (the legacy only assigned for amounts above 0).</summary>
    public static decimal TaxExemption(decimal amount, int taxYear, decimal current, int maxExemption)
    {
        var value = current;
        if (amount > 0)
        {
            value = amount * 1 / 3;
            if (value > maxExemption) value = maxExemption;
        }
        return taxYear < 2022 ? 0 : value;
    }

    public static int MaxExemption(int taxYear) => taxYear >= 2024 ? 500000 : 450000;

    /// <summary>One line of the "Calculation of Tax Liability" table.</summary>
    public record SlabResult(string Description, decimal TaxableIncome, decimal Tax);

    /// <summary>
    /// The tax slab loop of both builders. <paramref name="residentLayout"/> = the legacy <c>flag</c> (resident slabs). <paramref name="newRules"/> = the builder of 2022 on: the amount to share is rounded
    /// (not for GIZ) and every slab's tax is rounded; the older builder rounds the amount for everybody and keeps the slab tax unrounded.
    /// </summary>
    public static List<SlabResult> TaxSlabResults(IReadOnlyList<TaxSlabRow> slabs, decimal taxable, bool residentLayout, bool giz, bool newRules)
    {
        var result = new List<SlabResult>();
        var x = newRules && giz ? taxable : R(taxable);
        var i = 0;
        foreach (var slab in slabs)
        {
            i++;
            string description;
            if (i == 1)
            {
                if (residentLayout) description = "On first Tk. " + Money(R(slab.Slab)) + " @" + Number(R(slab.Rate)) + "%";
                else if (slab.Slab > 9999999) description = "On total amount @" + Number(R(slab.Rate)) + "%";
                else description = "On first Tk. " + Number(R(slab.Rate)) + "%";                              // the legacy text, as it is
            }
            else if (i == slabs.Count) description = "On balance amount @" + Number(R(slab.Rate)) + "%";
            else description = "On next Tk. " + Money(R(slab.Slab)) + " @" + Number(R(slab.Rate)) + "%";

            decimal taxableIncome;
            if (x < slab.Slab) { taxableIncome = x; x = 0; }
            else { taxableIncome = slab.Slab; x -= slab.Slab; }
            var tax = taxableIncome * slab.Rate * 0.01m;
            result.Add(new SlabResult(description, taxableIncome, newRules ? R(tax) : tax));
        }
        return result;
    }

    private static string Number(decimal d) => d.ToString(CultureInfo.InvariantCulture);

    // ---- the report --------------------------------------------------------------------------------------------------------------------------------------
    private static string Join(DateTime d) => d.ToString("MMMM dd,yyyy", Us);

    private static List<(string, string, string?, string?)> InfoRows(EmployeeDetailsInfo e, string incomeYear) =>
    [
        ("Employee Code", e.EmployeeCode, "Employee Name", e.EmployeeName),
        ("Designation", e.EmployeeDesignation.Split(':')[0], "Joining Date", Join(e.JoinDate)),
        ("Company Name", e.CompanyName, "TIN", e.TIN),
        ("Income Year", incomeYear, null, null),
    ];

    /// <summary>
    /// The yearly tax computation of one employee: the document, or the legacy message (not yet activated for the current income year / not available). <paramref name="newBuilder"/> = false is the older
    /// builder (only the admin single page picks it, for income years before 2022).
    /// </summary>
    public async Task<(ReportDocument? Document, string? Message)> YearlyTaxAsync(string domain, string companyCode, string employeeCode, string incomeYear, string? currentIncomeYear, bool newBuilder, CancellationToken ct)
    {
        var parts = incomeYear.Split('-');
        var lastYear = parts[1];
        var taxYear = Convert.ToInt32(parts[0], CultureInfo.InvariantCulture);
        var startMonth = taxYear * 100 + 7;
        var endMonth = Convert.ToInt32(parts[1], CultureInfo.InvariantCulture) * 100 + 6;
        var maxExemption = MaxExemption(taxYear);
        var npe = () => new NullReferenceException("Object reference not set to an instance of an object.");

        if (incomeYear == currentIncomeYear)
        {
            var maximumSl = await MaximumSlAsync(domain, companyCode, employeeCode, incomeYear, ct) - Convert.ToInt32(lastYear, CultureInfo.InvariantCulture) * 100;
            if (maximumSl < 6) return (null, TaxYearlyNotActive(incomeYear, lastYear));
        }
        var lines = await IncomeLinesAsync(domain, companyCode, employeeCode, incomeYear, ct);
        if (lines is null) return (null, TaxYearlyNotAvailable(incomeYear));

        var totalTaxableIncome = lines.Sum(l => l.Taxable);
        var othersIncome = await OtherIncomeAsync(domain, companyCode, employeeCode, incomeYear, ct);
        totalTaxableIncome += othersIncome;
        var option = await TaxOptionAsync(domain, incomeYear, ct) ?? throw npe();
        var bcshrs3 = domain == "BCSHRS3";

        // the older builder needs the investment limit; the new one never prints it
        decimal limit = 0, actualInvestment = 0;
        if (!newBuilder)
        {
            limit = totalTaxableIncome;
            if (option.PfInvestmentLimit == "NO")
            {
                var cash = await TotalCashAmountAsync(domain, companyCode, employeeCode, incomeYear, ct);
                if (cash > 0) limit -= cash;
            }
            limit = limit * option.MaxPct * 0.01m;
            if (limit > option.MaxAmt) limit = await TotalInvestmentAsync(domain, companyCode, employeeCode, ct) > 0 ? option.MaxShareAmt : option.MaxAmt;
            actualInvestment = await EmployeeInvestmentTotalAsync(domain, companyCode, employeeCode, incomeYear, ct);
        }
        var previous = await PreviousIncomeAsync(domain, companyCode, employeeCode, incomeYear, "June", ct, withDca: bcshrs3);
        decimal investmentLimitAmount = previous?.InvestmentLimit ?? 0, investmentAmount = previous?.Investment ?? 0, dca = previous?.TaxRefundDca ?? 0, sat = previous?.TaxRefundSat ?? 0;

        decimal countable = 0, investmentRebate = 0;
        List<TaxSlabRow>? investmentSlabs = null;
        List<TaxSlabRow> investmentSlabsOnTaxable = [];
        if (!newBuilder)
        {
            if (actualInvestment > limit) actualInvestment = limit;
            countable = actualInvestment > investmentLimitAmount ? investmentLimitAmount : actualInvestment;
            investmentSlabs = await InvestmentSlabsAsync(domain, incomeYear, ct);
            if (investmentSlabs is not null)
            {
                var n = actualInvestment;
                decimal t = 0;
                foreach (var s in investmentSlabs)
                {
                    decimal slab;
                    if (n < s.Slab) { slab = n; n = 0; }
                    else { slab = s.Slab; n -= slab; }
                    t += slab * s.Rate * 0.01m;
                }
                investmentRebate = t;
            }
            else
            {
                investmentSlabsOnTaxable = await InvestmentSlabsOnTaxableIncomeAsync(domain, incomeYear, ct);
                investmentRebate = OnTaxableRebate(investmentSlabsOnTaxable, totalTaxableIncome + othersIncome, countable).Rebate;
            }
        }

        var employee = await EmployeeDetailsAsync(domain, companyCode, employeeCode, ct) ?? throw npe();
        List<TaxSlabRow> slabs;
        var residentLayout = false;
        if (employee.ResidentStatus == "Resident" || (employee.ResidentStatus != "Resident" && employee.Bangladeshi == "YES" && option.BangNonresEqRes == "YES"))
        {
            if (newBuilder) slabs = await TaxSlabsNewAsync(domain, incomeYear, employee.TaxSlabType != 0 ? employee.TaxSlabType : employee.Gender == "Female" ? 1 : 2, ct);
            else slabs = employee.Gender == "Female" ? await TaxSlabsWomanAsync(domain, incomeYear, ct) : await TaxSlabsResidentAsync(domain, incomeYear, ct);
            residentLayout = true;
        }
        else slabs = newBuilder ? await TaxSlabsNewAsync(domain, incomeYear, 3, ct) : await TaxSlabsNonResidentAsync(domain, incomeYear, ct);

        // the exemption the slabs are made from (income of the components + others) ...
        var giz = companyCode.ToUpperInvariant() == "GIZ";
        var exemptionForSlabs = newBuilder ? TaxExemption(totalTaxableIncome, taxYear, 0, maxExemption) : OldExemption(totalTaxableIncome, taxYear, 0);
        var results = TaxSlabResults(slabs, totalTaxableIncome - exemptionForSlabs, residentLayout, giz, newBuilder);
        var totaltax = results.Sum(s => s.Tax);
        var totalT = results.Sum(s => s.TaxableIncome);

        var taxDeduction = await TaxDeductionAsync(domain, companyCode, employeeCode, incomeYear, ct);
        var taxRefund = await TaxRefundAsync(domain, companyCode, employeeCode, incomeYear, ct);

        // ... and the exemption that is printed (income of the components only): the legacy computed it a second time and, with other income, the two differ
        var totalCash = lines.Sum(l => l.Cash);
        var totalTaxable = lines.Sum(l => l.Taxable);
        var exemptionPrinted = newBuilder ? TaxExemption(totalTaxable, taxYear, exemptionForSlabs, maxExemption) : OldExemption(totalTaxable, taxYear, exemptionForSlabs);

        var blocks = new List<DocBlock>();
        blocks.Add(new DocTitle("Income Tax Computation for the Income Year " + incomeYear, Visible: newBuilder));
        blocks.Add(new DocInfo(InfoRows(employee, incomeYear), "Employee information"));
        blocks.Add(new DocHeading("1) Salary Breakdown:"));
        blocks.Add(new DocGrid("Salary breakdown",
            ["SL", "Salary Component", "Salary Income BDT", "Allowable Exemption BDT", "Add. for noncash benefit BDT", "Taxable Income BDT"], [false, false, true, true, true, true],
            lines.Select((l, i) => (IReadOnlyList<string>)[(i + 1).ToString(CultureInfo.InvariantCulture), l.Name, Money(l.Cash), Money(l.Exemption), Money(l.AddAmount), Money(l.Taxable)]).ToList(),
            [new DocCell("Total:", 2), new DocCell(Money(totalCash)), new DocCell(Money(totalTaxable), 3)], RowHeader: 1, Widths: [0.45f, 2.4f, 1.4f, 1.4f, 1.5f, 1.4f]));

        var top = new List<DocAmount> { new("2) Income from others(if any):", Money(othersIncome)), new("3) Total  Income BDT:", Money(totalTaxable + othersIncome), Bold: true) };
        if (newBuilder)
        {
            if (taxYear >= 2022 && taxYear < 2024) top.Add(new("Less:Allowable Exemption (1/3 of Total Income or 450,000 whichever is lower):", Money(exemptionPrinted), Bold: true));
            else if (taxYear >= 2024) top.Add(new("Less:Allowable Exemption (1/3 of Total Income or 500,000 whichever is lower):", Money(exemptionPrinted), Bold: true));
        }
        else if (taxYear >= 2022) top.Add(new("Less:Allowable Exemption (1/3 of Total Income or 450,000 whichever is lower):", Money(exemptionPrinted), Bold: true));
        top.Add(new("4) Total Taxable Income BDT:", Money(totalTaxable + othersIncome - exemptionPrinted), Bold: true));
        blocks.Add(new DocAmounts(top, "Total income and taxable income"));

        blocks.Add(new DocHeading("5) Calculation of Tax Liability:"));
        blocks.Add(new DocGrid("Calculation of tax liability",
            ["SL", "Tax Slab", "Taxable Income", "Calculated Tax BDT"], [false, false, true, true],
            results.Select((s, i) => (IReadOnlyList<string>)[(i + 1).ToString(CultureInfo.InvariantCulture), s.Description, Money(newBuilder && giz ? s.TaxableIncome : R(s.TaxableIncome)), Money(R(s.Tax))]).ToList(),
            [new DocCell("Total:", 2), new DocCell(Money(newBuilder && giz ? totalT : R(totalT))), new DocCell(Money(R(totaltax)))], RowHeader: 1, Widths: [0.5f, 3.5f, 2f, 2f]));

        if (newBuilder)
        {
            var totalTaxableIncomeForRebate = totalTaxable + othersIncome - exemptionPrinted;
            var maximumTaxRebate = totalTaxableIncomeForRebate * 0.2m;
            blocks.Add(new DocHeading("6) Eligible investment limit for maximum tax rebate is BDT. " + Money(R(maximumTaxRebate))));
            blocks.Add(new DocHeading("7) Calculation of tax credit on allowable Investment:", Bold: true));
            var p = totalT * 0.03m;
            var q = investmentAmount * 0.15m;
            const decimal r = 1000000m;
            var min = p < q ? (p < r ? p : r) : (q < r ? q : r);
            var credit = new List<DocAmount>
            {
                new("A. Tax credit @3% on taxable income", Money(R(p)), Indent: 1),
                new("B. 15% of actual allowable investment[Actual Investment BDT. " + Money(investmentAmount) + "]", Money(R(q)), Indent: 1),
                new("C. Maximum credit", Money(R(r)), Indent: 1),
                new("D. Tax Rebate Allowed(whichever is lower)", "(" + Money(R(min)) + ")", Indent: 1, Underline: true),
            };
            blocks.Add(new DocAmounts(credit, "Tax credit on allowable investment"));

            var minimumTax = await MinimumTaxAsync(domain, incomeYear, string.IsNullOrEmpty(employee.TaxArea) ? "Dhk & Ctg" : employee.TaxArea, ct);
            decimal tax = 0;
            if (totaltax > 0)
            {
                var rate = minimumTax ?? throw npe();
                tax = rate > totaltax - min ? rate : totaltax - min;
            }
            var alreadyDeducted = taxDeduction + taxRefund + dca + sat;
            tax = R(tax);
            if (employee.CompanyCode != "GIZ") { taxDeduction = R(taxDeduction); alreadyDeducted = R(alreadyDeducted); }

            blocks.Add(new DocAmounts([new("8) Net tax Payable", Money(tax), Bold: true)], "Net tax payable"));
            blocks.Add(new DocHeading("9) Tax already deducted:", Bold: true));
            var deducted = new List<DocAmount> { new("Tax already deducted", Money(taxDeduction), Indent: 1), new("Tax refund from last year  /AIT/Adjustment", Money(taxRefund), Indent: 1) };
            if (bcshrs3 && previous is not null)
            {
                deducted.Add(new("DCA", Money(previous.TaxRefundDca), Indent: 1));
                deducted.Add(new("Service awarded tax", Money(previous.TaxRefundSat), Indent: 1));
            }
            deducted.Add(new("Total tax already deducted", "(" + Money(Math.Abs(alreadyDeducted)) + ")", Underline: true, LabelVisible: false));
            blocks.Add(new DocAmounts(deducted, "Tax already deducted"));
            var due = R(tax - alreadyDeducted);
            blocks.Add(new DocAmounts([due >= 0 ? new DocAmount("10) Tax due for deduction BDT:", Money(due), Bold: true) : new DocAmount("10) Excess tax Deduction BDT:", Money(due * -1), Bold: true)], "Tax due or excess deduction"));
        }
        else
        {
            blocks.Add(new DocHeading("6) Calculation of tax credit on allowable Investment:", Bold: true));
            var incomeType = option.InvestmentLimitInTotalIncome == "YES" ? "total income" : "taxable income";
            blocks.Add(new DocAmounts(
            [
                new("a) Investment allowance limit - " + Number(R(option.MaxPct)) + " % of " + incomeType + " Subject to maximum of Taka" + R(option.MaxAmt).ToString("0,0", Us), Money(R(investmentLimitAmount)), Indent: 1),
                new("b) Actual Investment", Money(investmentAmount), Indent: 1),
            ], "Investment allowance"));
            blocks.Add(new DocHeading("Tax rebate on investment"));
            if (investmentSlabs is not null)
            {
                var rows = new List<IReadOnlyList<string>>();
                decimal totalRebate = 0, totalSlab = 0, n = investmentLimitAmount;
                var i = 0;
                foreach (var s in investmentSlabs)
                {
                    var text = (i == 0 ? "First Tk. " : "Next Tk. ") + Money(R(s.Slab)) + " @" + Number(R(s.Rate)) + "%";
                    i++;
                    decimal slab;
                    if (n < s.Slab) { slab = n; n = 0; }
                    else { slab = s.Slab; n -= slab; }
                    var rebate = R(slab * s.Rate * 0.01m);
                    totalRebate += rebate;
                    totalSlab += R(slab);
                    if (rebate > 0) rows.Add([text, Money(R(slab)), Money(R(rebate))]);
                }
                blocks.Add(new DocGrid("Tax rebate on investment", ["Investment Slab", "Investment Amount", "Calculated Rebate BDT"], [false, true, true], rows,
                    [new DocCell("Total tax rebate on investment"), new DocCell(Money(totalSlab)), new DocCell(Money(R(totalRebate)))], RowHeader: 0, Widths: [3f, 1.5f, 1.5f]));
            }
            else
            {
                var (rebate, rate) = OnTaxableRebate(investmentSlabsOnTaxable, totalTaxableIncome + othersIncome, countable);
                blocks.Add(new DocGrid("Tax rebate on investment", ["Investment Slab", "Investment Amount", "Calculated Rebate BDT"], [false, true, true],
                    [[decimal.Round(rate, 0).ToString(CultureInfo.InvariantCulture) + " % rebate on actual investment amount", Money(countable), Money(R(rebate))]], null, RowHeader: 0, Widths: [3f, 1.5f, 1.5f]));
            }

            // the net tax payable of the older builder: slab tax less the rebate, the minimum tax, rounded
            var y = R(totaltax);
            var x = y - R(investmentRebate);
            var taxReturn = await TaxReturnAsync(domain, companyCode, employeeCode, (Convert.ToInt32(lastYear, CultureInfo.InvariantCulture) - 1).ToString(CultureInfo.InvariantCulture) + "-" + lastYear, ct);
            if (x + R(investmentRebate) == 0 && taxReturn == 0) x = 0;
            else if (await MinimumTaxAsync(domain, incomeYear, employee.TaxArea, ct) is { } minimum && x < minimum) x = minimum;
            var taxPayable = R(x);

            blocks.Add(new DocAmounts([new("7) Net tax Payable", Money(taxPayable), Bold: true)], "Net tax payable"));
            blocks.Add(new DocHeading("8) Tax already deducted:", Bold: true));
            var deducted = new List<DocAmount> { new("Tax already deducted", Money(taxDeduction), Indent: 1), new("Tax refund from last year  /AIT/Adjustment", Money(taxRefund), Indent: 1) };
            if (bcshrs3)
            {
                var pv = previous ?? throw npe();
                deducted.Add(new("DCA", Money(pv.TaxRefundDca), Indent: 1));
                deducted.Add(new("Service awarded tax", Money(pv.TaxRefundSat), Indent: 1));
            }
            var already = taxDeduction + taxRefund + dca + sat;
            deducted.Add(new("Total tax already deducted", "(" + Money(Math.Abs(already)) + ")", Underline: true, LabelVisible: false));
            blocks.Add(new DocAmounts(deducted, "Tax already deducted"));
            blocks.Add(new DocAmounts([new("9) Tax due for deduction BDT:", Money(taxPayable - already), Bold: true)], "Tax due for deduction"));
        }

        if (bcshrs3)
        {
            blocks.Add(new DocRule());
            var deductions = await EmployeeTaxDeductionsAsync(domain, companyCode, employeeCode, startMonth, endMonth, ct);
            blocks.Add(new DocGrid("Monthly tax deductions", ["Monthly Tax Deductions", "Amount(BDT)"], [false, true], DeductionRows(deductions), [new DocCell("Total:"), new DocCell(Money(deductions.Sum(d => d.Amount)))], RowHeader: 0, Widths: [3f, 2f]));
        }

        var title = $"Income Tax Computation {incomeYear} - {employee.EmployeeName}";
        return (new ReportDocument(title, employee.CompanyName, "Yearly Tax Computation", blocks), null);
    }

    /// <summary>The monthly tax deduction lines: first the "Salary/1" ones as "Month-Year", then the others by their item text.</summary>
    public static List<IReadOnlyList<string>> DeductionRows(IEnumerable<MonthlyTaxDeduction> deductions) =>
        deductions.Where(d => d.Item == "Salary/1").Select(d => (IReadOnlyList<string>)[d.MonthName + "-" + d.CalculationYear, Money(d.Amount)])
            .Concat(deductions.Where(d => d.Item != "Salary/1").Select(d => (IReadOnlyList<string>)[d.Item, Money(d.Amount)])).ToList();

    /// <summary>The older builder's exemption: 1/3 of the amount, at most 450,000, none before 2022.</summary>
    private static decimal OldExemption(decimal amount, int taxYear, decimal current) => TaxExemption(amount, taxYear, current, 450000);

    /// <summary>The investment rebate "on taxable income": the rate of the first slab above the income applies to the countable investment. <c>Rate</c> is that slab's rate (0 when none).</summary>
    public static (decimal Rebate, decimal Rate) OnTaxableRebate(IReadOnlyList<TaxSlabRow> slabs, decimal income, decimal countable)
    {
        decimal t = 0, rate = 0;
        foreach (var s in slabs)
            if (income < s.Slab) { t = countable * s.Rate * 0.01m; rate = s.Rate; break; }
        return (t, rate);
    }

    private Task<List<TaxSlabRow>> TaxSlabsNewAsync(string domain, string incomeYear, long type, CancellationToken ct) => TaxSlabsAsync(domain, incomeYear, type, ct);

    /// <summary>The report or, instead of it, the legacy message as a page of its own (the scope print).</summary>
    public async Task<ReportDocument> YearlyTaxPageAsync(string domain, string companyCode, string employeeCode, string incomeYear, string? currentIncomeYear, bool newBuilder, CancellationToken ct)
    {
        var (doc, message) = await YearlyTaxAsync(domain, companyCode, employeeCode, incomeYear, currentIncomeYear, newBuilder, ct);
        return doc ?? new ReportDocument("Income Tax Computation " + incomeYear, "BCSHRS", "Yearly Tax Computation", [new DocMessage(message ?? "")]);
    }

    /// <summary>The admin single page picks the older builder for income years before 2022; everything else (member page, admin list, admin Print) always uses the new one.</summary>
    public static bool UsesNewYearlyBuilder(string incomeYear) => Convert.ToInt32(incomeYear.Split('-')[0], CultureInfo.InvariantCulture) >= 2022;
}
