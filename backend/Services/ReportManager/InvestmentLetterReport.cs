using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BCSHRS.Services.ReportManager;

/// <summary>InvestmentLetter (SP user_SelectInvestmentLetterSingleItem): who, which company, how much he / she must invest.</summary>
public record InvestmentLetterItem(string CompanyName, string EmployeeName, string Designation, string Department, decimal Investment, string Address, string AssessYear, string CompanyGroup);

/// <summary>A tax slab line (SP sp_GetTaxSlab).</summary>
public record TaxSlabRow(decimal Slab, decimal Rate);

/// <summary>PrevIncomeCalculation (SP sp_GetPreviousIncome, the first row): the income figures of the tax computation (the letter needs the three taxable amounts; the tax computation reports use all of them).</summary>
public record PreviousIncome(decimal PreviousTotal, decimal PreviousTaxable, decimal FutureTotal, decimal FutureTaxable, decimal InvestmentLimit, decimal Investment, decimal Rebate, decimal TaxPayable,
    decimal PrevTaxDeduction, decimal TaxRefund, decimal MonRemaining, decimal TaxDeduction, string PayReference, decimal TotalTaxable, decimal ExchangeRate,
    decimal TaxRefundDca = 0, decimal TaxRefundSat = 0);

/// <summary>The figures and names of one investment letter (the text of both the HTML and the PDF is made from this).</summary>
public record InvestmentLetterData(string EmployeeName, string Designation, string CompanyName, string IncomeYear, string AssessYear, decimal Investment, string InvestmentWords, decimal DeductedPf,
    decimal ActualInvestment, string ActualInvestmentWords, string LastYear, bool ExcludingPf);

/// <summary>A page of an investment letter PDF: the letter or the message that replaces it.</summary>
public record InvestmentLetterPage(InvestmentLetterData? Data, string? Message = null);

/// <summary>
/// Step 7.3 / A3: the Investment Notification Letter — the member button (InvestmentLetter2) and the admin button (InvestmentLetter1, one employee or a scope). Both call the same builder in the legacy,
/// ReportManager.CreateTaxableInvestmentLetter (the older CreateInvestmentLetter / CreateHSBCInvestmentLetter are not used by these pages). Same loaders and rules, ported one to one.
/// </summary>
public partial class MemberReportService
{
    public const string NoInvestmentPermission = "Sorry, You have not enough permission to read investment data.";
    public const string NoInvestmentAccess = "You don't have access to view your investment notification letter. Please contact your HR or payroll contact point at BCS.";
    public const string InvestmentNotApplicable = "Sorry, Investement  is not applicable for you.";
    public static string InvestmentNotAvailable(string incomeYear) => "Sorry, Investement Letter for the income year " + incomeYear + " is not available in the system";

    // ---- loaders -----------------------------------------------------------------------------------------------------------------------------------------
    private static decimal Dec(SqlDataReader r, string column) { var o = r.GetOrdinal(column); return r.IsDBNull(o) ? 0m : r.GetDecimal(o); }
    private static string Txt(SqlDataReader r, string column) { var o = r.GetOrdinal(column); return r.IsDBNull(o) ? "" : r.GetString(o); }

    /// <summary>SalaryComponentDB.GetInvestmentLetterItem: the first row, null when the employee has no investment row for the income year.</summary>
    public async Task<InvestmentLetterItem?> InvestmentItemAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectInvestmentLetterSingleItem", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@employee_code", employeeCode);
        cmd.Parameters.AddWithValue("@income_yr", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new InvestmentLetterItem(Txt(r, "cname"), Txt(r, "ename"), Txt(r, "desig"), Txt(r, "dept"), Dec(r, "invst"), Txt(r, "addr"), Txt(r, "assess_yr"), Txt(r, "company_group"));
    }

    /// <summary>TaxComputationDB.GetTaxSlabNew: the slabs of an income year for a tax slab type (1 female resident, 2 other resident, 3 non-resident), in the SP's order; empty when there are none.</summary>
    public async Task<List<TaxSlabRow>> TaxSlabsAsync(string domain, string incomeYear, long slabType, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetTaxSlab", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@incomeYear", incomeYear);
        cmd.Parameters.AddWithValue("@slab_type", slabType);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<TaxSlabRow>();
        while (await r.ReadAsync(ct)) list.Add(new TaxSlabRow(Dec(r, "slab"), Dec(r, "rate")));
        return list;
    }

    /// <summary>TaxComputationDB.GetMaximumSl: the last absolute month (yyyymm) of the employee's salary in the income year; 0 when there is none.</summary>
    public async Task<int> MaximumSlAsync(string domain, string companyCode, string employeeCode, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_SelectMaximumSL", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@incomeYear", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Convert.ToInt32(r["abs_mon_SL"]) : 0;
    }

    /// <summary>TaxComputationDB.GetPreviousIncme: the first row of sp_GetPreviousIncome (pay reference "Salary/1"), null when there is none. NULL columns are 0 (the legacy GetDecimal threw).</summary>
    public async Task<PreviousIncome?> PreviousIncomeAsync(string domain, string companyCode, string employeeCode, string incomeYear, string monthName, CancellationToken ct, bool withDca = false)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetPreviousIncome", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@incomeYear", incomeYear);
        cmd.Parameters.AddWithValue("@monthName", monthName);
        cmd.Parameters.AddWithValue("@payRef", "Salary/1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new PreviousIncome(Dec(r, "prev_total"), Dec(r, "prev_taxable"), Dec(r, "future_total"), Dec(r, "future_taxable"), Dec(r, "invst_limit"), Dec(r, "invst"), Dec(r, "rebate"),
            Dec(r, "tax_payable"), Dec(r, "prev_tax_ded"), Dec(r, "tax_refund"), Dec(r, "mon_remaining"), Dec(r, "ded_tax"), Txt(r, "payref"), Dec(r, "total_taxable"), Dec(r, "exch_rate"),
            withDca ? Dec(r, "tax_refund_dca") : 0, withDca ? Dec(r, "tax_refund_sat") : 0);          // only the DCA flavour of the legacy fill (company database BCSHRS3) reads these two
    }

    /// <summary>CompanyInfoDB.GetCurrentMonth(company, domain, empCode): SP user_SelectCurrentMonthNew — the employee's latest month and the months remaining; null when there is no row.</summary>
    public async Task<CurrentMonthInfo?> EmployeeCurrentMonthAsync(string domain, string companyCode, string employeeCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectCurrentMonthNew", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@emp_code", employeeCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new CurrentMonthInfo(Convert.ToInt32(r["absoluteMonth"]), Convert.ToInt32(r["MonthRemaining"]));
    }

    /// <summary>PFDB.GetEmployeeContrHSBC (SP GetEmployeeContribution): the employee's PF contribution between two absolute months; the LAST row's <c>total</c> (a NULL is 0 here, the legacy cast failed).</summary>
    public async Task<decimal> PfContributionAsync(string domain, string companyCode, string employeeCode, int startMonth, int endMonth, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetEmployeeContribution", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@startMonth", startMonth);
        cmd.Parameters.AddWithValue("@endMonth", endMonth);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        decimal total = 0;
        while (await r.ReadAsync(ct)) total = Dec(r, "total");
        return total;
    }

    /// <summary>PFDB.GetCurrentMonthPFContribution (SP GetCurrentMonthPFContribution): the PF amount of one month, the LAST row's <c>cashamt_currcy</c>.</summary>
    public async Task<decimal> CurrentMonthPfAsync(string domain, string companyCode, string employeeCode, int absoluteMonth, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetCurrentMonthPFContribution", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@absMonSl", absoluteMonth);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        decimal total = 0;
        while (await r.ReadAsync(ct)) total = Dec(r, "cashamt_currcy");
        return total;
    }

    // ---- the letter --------------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// ReportManager.CreateTaxableInvestmentLetter: the data of the letter, or the legacy message — no investment row ("... is not available in the system"), or the employee's taxable income is below the first
    /// zero-rate slab ("Investement  is not applicable for you."). <paramref name="excludingPf"/> = the company flag CanExcludingPF (the PF sentence of the letter).
    /// </summary>
    public async Task<(InvestmentLetterData? Data, string? Message)> InvestmentLetterAsync(string domain, string companyCode, string employeeCode, string incomeYear, bool excludingPf, CancellationToken ct)
    {
        var parts = incomeYear.Split('-');
        var firstYear = parts[0];
        var lastYear = parts[1];

        var item = await InvestmentItemAsync(domain, companyCode, employeeCode, incomeYear, ct);
        if (item is null) return (null, InvestmentNotAvailable(incomeYear));

        var employee = await EmployeeDetailsAsync(domain, companyCode, employeeCode, ct) ?? throw new NullReferenceException("Object reference not set to an instance of an object.");
        long slabType;
        if (employee.ResidentStatus == "Resident" || (employee.ResidentStatus != "Resident" && employee.Bangladeshi == "YES")) slabType = employee.Gender == "Female" ? 1 : 2;
        else slabType = 3;
        decimal minimumTaxableIncome = 0;
        foreach (var slab in await TaxSlabsAsync(domain, incomeYear, slabType, ct))
            if (slab.Rate == 0) { minimumTaxableIncome = slab.Slab; break; }                                     // the first zero-rate slab

        var maximumSl = await MaximumSlAsync(domain, companyCode, employeeCode, incomeYear, ct);
        var monthName = new DateTimeFormatInfo().GetMonthName(maximumSl % 100);                                   // 0 or an impossible month throws, as the legacy
        var previous = await PreviousIncomeAsync(domain, companyCode, employeeCode, incomeYear, monthName, ct);
        decimal totalTaxable = 0;
        if (previous is not null) totalTaxable = previous.PreviousTaxable + previous.FutureTaxable + previous.TotalTaxable;
        if (totalTaxable < minimumTaxableIncome) return (null, InvestmentNotApplicable);

        var startAbs = Convert.ToInt32(firstYear, CultureInfo.InvariantCulture) * 100 + 7;
        var endAbs = Convert.ToInt32(lastYear, CultureInfo.InvariantCulture) * 100 + 6;
        var current = await EmployeeCurrentMonthAsync(domain, companyCode, employeeCode, ct) ?? throw new NullReferenceException("Object reference not set to an instance of an object.");
        var totalPf = await PfContributionAsync(domain, companyCode, employeeCode, startAbs, endAbs, ct);
        decimal forecastPf = 0;
        if (current.AbsoluteMonth < endAbs)
        {
            var currentMonthPf = await CurrentMonthPfAsync(domain, companyCode, employeeCode, current.AbsoluteMonth, ct);
            forecastPf = currentMonthPf * (current.MonthRemaining - 1);
            forecastPf *= 2;
        }
        var deductedPf = totalPf + forecastPf;
        var actual = item.Investment - deductedPf;
        if (actual < 0) actual = 0;
        return (new InvestmentLetterData(item.EmployeeName, item.Designation.Split(':')[0], item.CompanyName, incomeYear, item.AssessYear, item.Investment,
            InWords.English(item.Investment.ToString(CultureInfo.InvariantCulture)), deductedPf, actual, InWords.English(actual.ToString(CultureInfo.InvariantCulture)), lastYear, excludingPf), null);
    }

    /// <summary>The company switch of the member page: CanSeeInvestmentLetter, which the member dashboard (GetMemberReportAccess) forces off for two GIZ employees.</summary>
    public static bool MemberMaySeeInvestmentLetter(CompanyInformationModel company, MemberContext who) =>
        company.CanSeeInvestmentLetter && !(who.CompanyCode == "GIZ" && (who.EmployeeCode == "92898" || who.EmployeeCode == "261176"));

    // ---- the words of the letter (HTML and PDF share them) -----------------------------------------------------------------------------------------------------
    private const string Nbsp = " ";

    public static string LetterSubject(InvestmentLetterData d) =>
        $"Subject:{Nbsp}Investment in approved securities for the purpose of income tax rebate for the income year:{d.IncomeYear}{Nbsp}(assessment year:{Nbsp}{d.AssessYear})";
    public static string LetterDear(InvestmentLetterData d) => $"Dear {Nbsp}{d.EmployeeName},";

    public static string LetterIntro(InvestmentLetterData d) =>
        "You are aware that every employee is required to invest in approved securities/instruments each year for income tax rebate . As per your present salary and benefits, you are required to invest at least an amount of Tk "
        + Money(d.Investment) + " ( " + d.InvestmentWords + " )  during the income year " + d.IncomeYear + " but not later than 30th June " + d.LastYear + " to get maximum tax rebate.";

    /// <summary>The three pieces of the PF sentence (before, bold, after); null when the company does not exclude PF.</summary>
    public static (string Before, string Bold, string After)? LetterPf(InvestmentLetterData d) => !d.ExcludingPf ? null : (
        "Since you are a member of Govt. recognized PF Trust, contribution to PF Trust Tk. " + Money(d.DeductedPf) + " (both contribution till June " + d.LastYear
            + ") can be shown as eligible investment to claim tax rebate. So you may plan to invest remaining balance ",
        "Tk. " + Money(d.ActualInvestment) + "( " + d.ActualInvestmentWords + " )",
        " (Tk. " + Money(d.Investment) + "- Tk." + Money(d.DeductedPf) + " PF amount) for further investment to eligible investment mode as guided in the following para.");

    public static string LetterNote(InvestmentLetterData d) =>
        "Please, note that your estimated tax burden has been calculated considering maximum tax rebate assuming that you will invest the required amount in approved securities/instruments during the income year "
        + d.IncomeYear + " . If you do not or partially invest , you will get no rebate or partial rebate, as the case may be, and accordingly your tax burden/tax deduction will be increased. For your convenience we provide below list of eligible investments for availing the Tax Rebate:";

    public static readonly string[] EligibleInvestments =
    [
        "I)Life insurance premium paid by an individual",
        "II)Contribution to Benevolent Fund and Group Insurance Scheme",
        "III)Contribution to Govt. recognized provident fund,pension fund and other funds",
        "IV)Investment in stocks and Shares of listed companies",
        "V)Investment in Unit Certificate ,Govt. securities (Shanchay Patra) etc.-not exceeding BDT 500,000",
        "VI)Govt. approved Deposit Pension Scheme(DPS) not exceeding Taka 120,000",
        "VII)Donation to a charitable Hospital",
        "VIII)Donation to organization for the welfare of the retarded people",
        "IX)Donation to Zakat Fund ",
    ];

    public const string LetterFooter = "[Software generated letter-Signature is not required]";

    /// <summary>The letter as accessible HTML: a lettered article — address lines, subject, salutation, paragraphs, the list of eligible investments, closing, footer note, "RESTRICTED".</summary>
    public static string InvestmentLetterHtml(InvestmentLetterData d)
    {
        var h = new StringBuilder();
        h.Append("<article class=\"investment-letter\" lang=\"en\">");
        h.Append($"<p>{E(d.EmployeeName)}<br />{E(d.Designation)}<br />{E(d.CompanyName)}</p>");
        h.Append($"<h3>{E(LetterSubject(d))}</h3>");
        h.Append($"<p>{E(LetterDear(d))}</p>");
        h.Append($"<p style=\"text-align:justify\">{E(LetterIntro(d))}");
        if (LetterPf(d) is { } pf) h.Append($"{E(pf.Before)}<strong>{E(pf.Bold)}</strong>{E(pf.After)}");
        h.Append("</p>");
        h.Append($"<p style=\"text-align:justify\">{E(LetterNote(d))}</p>");
        h.Append("<ul class=\"eligible-investments\" style=\"list-style:none;padding-left:0\">");
        foreach (var line in EligibleInvestments) h.Append($"<li>{E(line)}</li>");
        h.Append("</ul>");
        h.Append($"<p>Thanking you.<br />Authorized Payroll Service Provider of<br />{E(d.CompanyName)}</p>");
        h.Append($"<p style=\"text-align:center\">{E(LetterFooter)}</p>");
        h.Append("<p><strong>RESTRICTED</strong></p>");
        h.Append("</article>");
        return h.ToString();
    }

    /// <summary>The member letter (InvestmentLetter2) after the permission checks: the letter or the legacy message.</summary>
    public async Task<MemberReportResult> MemberInvestmentLetterAsync(MemberContext who, CompanyInformationModel company, string incomeYear, CancellationToken ct)
    {
        var (data, message) = await InvestmentLetterAsync(who.Domain, who.CompanyCode, who.EmployeeCode, incomeYear, company.CanExcludingPF, ct);
        return data is null ? new MemberReportResult(E(message), true) : new MemberReportResult(InvestmentLetterHtml(data));
    }
}

/// <summary>The investment letter as a tagged PDF in the legacy layout (the letter is a small-font table of full-width rows: address lines, justified paragraphs, a bordered list, blank rows between).</summary>
public static class InvestmentLetterPdf
{
    public static byte[] Create(InvestmentLetterData data) => CreateMany([new InvestmentLetterPage(data)]);

    public static byte[] CreateMany(IReadOnlyList<InvestmentLetterPage> pages)
    {
        LegacyPdfStyle.Init();
        var first = pages.Select(p => p.Data).FirstOrDefault(d => d is not null);
        var document = Document.Create(container =>
        {
            foreach (var p in pages)
                container.Page(page =>
                {
                    LegacyPdfStyle.Page(page);
                    page.Content().SemanticLanguage("en-US").Element(c => { if (p.Data is null) c.SemanticParagraph().Text(p.Message ?? ""); else Letter(c, p.Data); });
                });
        });
        var title = pages.Count == 1 && first is not null ? $"Investment Notification Letter {first.IncomeYear} - {first.EmployeeName}" : "Investment Notification Letters";
        return LegacyPdfStyle.Describe(document, title, first?.CompanyName ?? "BCSHRS", "Investment Notification Letter").GeneratePdf();
    }

    private static void Letter(IContainer container, InvestmentLetterData d)
    {
        var line = LegacyPdfStyle.Body * 1.2f;                                              // the legacy "&nbsp;" row
        container.Column(col =>
        {
            col.Item().Height(line);
            col.Item().SemanticParagraph().Text(d.EmployeeName);
            col.Item().SemanticParagraph().Text(d.Designation);
            col.Item().SemanticParagraph().Text(d.CompanyName);
            col.Item().Height(line);
            col.Item().SemanticHeading1().Text(MemberReportService.LetterSubject(d)).FontSize(LegacyPdfStyle.Body).Justify();
            col.Item().Height(line);
            col.Item().SemanticParagraph().Text(MemberReportService.LetterDear(d));
            col.Item().Height(line);
            col.Item().SemanticParagraph().Text(t =>
            {
                t.Justify();
                t.Span(MemberReportService.LetterIntro(d));
                if (MemberReportService.LetterPf(d) is { } pf) { t.Span(pf.Before); t.Span(pf.Bold).Bold(); t.Span(pf.After); }
            });
            col.Item().Height(line);
            col.Item().SemanticParagraph().Text(MemberReportService.LetterNote(d)).Justify();
            col.Item().Height(line);
            col.Item().SemanticList().Column(list =>
            {
                foreach (var entry in MemberReportService.EligibleInvestments)
                    list.Item().Border(LegacyPdfStyle.LineWidth).BorderColor(LegacyPdfStyle.Line).PaddingVertical(LegacyPdfStyle.CellPadTall).PaddingHorizontal(LegacyPdfStyle.CellPad).SemanticListItem().SemanticListItemBody().Text(entry);
            });
            col.Item().Height(line * 3);
            col.Item().SemanticParagraph().Text(t => { t.Line("Thanking you."); t.Line("Authorized Payroll Service Provider of"); t.Span(d.CompanyName); });
            col.Item().Height(line);
            col.Item().AlignCenter().SemanticParagraph().Text(MemberReportService.LetterFooter);
            col.Item().SemanticParagraph().Text("RESTRICTED").Bold();
        });
    }
}
