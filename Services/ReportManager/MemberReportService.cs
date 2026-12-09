using System.Data;
using System.Globalization;
using System.Net;
using System.Text;
using BCSHRS.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Services.ReportManager;

/// <summary>Who is asking: the signed-in member (the legacy Session["CurrentMemberUser"]: user.CompanyProfile = the database, CompanyCode, EmployeeId).</summary>
public record MemberContext(string Domain, string CompanyCode, string EmployeeCode, int CompanyProfileId);

/// <summary>A report that answers HTML (the page put it into a div). <paramref name="Message"/> true = a plain text answer shown in the same place (not a report).</summary>
public record MemberReportResult(string Html, bool Message = false);

public class MemberReportRefused(string message, int status) : Exception(message) { public int Status { get; } = status; }

/// <summary>
/// Step 7: the reports of the member (employee) portal — the nine buttons of the member home page (REmployeeUI / PayrollReport.js): payslip, employee details, investment letter, yearly and monthly tax
/// computation, salary certificate, PF certificate, cost to the company, other reports. The legacy answered each as an HTML string built by ReportManager (WebMethods of Member/EmployeeUI.aspx.cs with the
/// MessageName "...2"); the member can only read his / her own data. The text and the numbers are the legacy ones; the markup is accessible (headings, captions, row / column headers).
/// </summary>
public partial class MemberReportService
{
    internal static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private readonly IConfiguration _config;
    private readonly ReportFoundationService _foundation;
    private readonly IdpDbContext _idp;
    public MemberReportService(IConfiguration config, ReportFoundationService foundation, IdpDbContext idp) { _config = config; _foundation = foundation; _idp = idp; }

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    // ---- the checks every member report starts with ------------------------------------------------------------------------------------------------
    /// <summary>
    /// WebEventManager.GetRoleWebEvent(RoleManager.GetRole("member").RoleId, event).CanRead: the permission of the ROLE "member" for one report (the legacy checked that role whatever roles the user
    /// has). False when the role has no row for the event.
    /// </summary>
    public async Task<bool> MemberRoleCanReadAsync(int webEventId, CancellationToken ct) =>
        (await _idp.Database.SqlQueryRaw<int>(
            "SELECT CAST(e.CanRead AS int) AS Value FROM dbo.RoleWebEvents e JOIN dbo.AspNetRoles r ON r.Id = e.RoleId WHERE r.Name = 'member' AND e.WebEventId = {0}", webEventId)
            .ToListAsync(ct)).FirstOrDefault() == 1;

    public static string MonthName(int monthNumber) => Us.DateTimeFormat.GetMonthName(monthNumber);

    /// <summary>The calendar year of a month of an income year "2015-2016": July to December belong to the first year, January to June to the second (ReportManager.GetCalculationYear).</summary>
    public static int CalculationYear(string incomeYear, int monthNumber)
    {
        var parts = incomeYear.Split('-');
        return Convert.ToInt32(monthNumber > 6 ? parts[0] : parts[1], CultureInfo.InvariantCulture);
    }

    /// <summary>ReportManager.CalculateLimit: the oldest month (yyyymm) a member may open — the latest salary month minus (accessible months − 1).</summary>
    public static int CalculateLimit(int latestAbsMonth, int accessibleMonths)
    {
        var current = new DateTime(latestAbsMonth / 100, latestAbsMonth % 100, 1);
        var limit = current.AddMonths(-(accessibleMonths - 1));
        return limit.Year * 100 + limit.Month;
    }

    /// <summary>
    /// The start of PaySlip / tax computation / cost to the company: "awaiting final approval" when the month is the company's current (not yet approved) month, "Data can not be viewed more than N
    /// month(s)." when it is older than the accessible months. Null when the report may be shown.
    /// </summary>
    public async Task<string?> MonthGateAsync(MemberContext who, CompanyInformationModel company, string monthName, int calculationYear, int monthNumber, CancellationToken ct, bool admin = false)
    {
        var abs = calculationYear * 100 + monthNumber;
        if (!admin && abs == company.CurrentMonth) return monthName + "," + calculationYear + " payroll process   is awaiting for final approval. ";
        var latest = await _foundation.CurrentMonthAsync(who.Domain, who.CompanyCode, ct) ?? throw new NullReferenceException("Object reference not set to an instance of an object.");
        if (abs < CalculateLimit(latest.AbsoluteMonth, company.NoofMonth))
            return "Data can not be viewed more than " + company.NoofMonth + " " + (company.NoofMonth <= 1 ? "month." : "months.");
        return null;
    }

    // ---- the data of the salary of one month ------------------------------------------------------------------------------------------------------------
    /// <summary>DoubleSided (the monthly aggregate of one employee, SP user_SelectMonthlyAgregateSingleItem; the first row: one row per pay reference).</summary>
    public record SalaryMonth(string CompanyName, string EmployeeCode, string EmployeeName, string Designation, string CompanyCode, decimal AbsoluteMonthSalary, string Currency, DateTime PayDate, string Tin, DateTime DateOfJoining);

    public async Task<SalaryMonth?> SalaryItemAsync(string domain, string employeeCode, string companyCode, int monthNumber, int calculationYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectMonthlyAgregateSingleItem", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@emp_code", employeeCode);
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@mon_mm", monthNumber);
        cmd.Parameters.AddWithValue("@cal_yr", calculationYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        DateTime D(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? DateTime.MinValue : r.GetDateTime(o); }
        var designation = S("desig_history");                                           // the designation of that month, else the current one
        if (string.IsNullOrEmpty(designation)) designation = S("desig");
        var abs = r.GetOrdinal("abs_mon_SL");
        return new SalaryMonth(S("cname"), S("code"), S("ename"), designation, S("company_code"), r.IsDBNull(abs) ? 0m : r.GetDecimal(abs), S("currency"), D("pay_date"), S("TIN"), D("join_date"));
    }

    /// <summary>The earning lines of the month: SP user_SelectMonthlyAgregateSalaryComponentList → (code, name, amount in the pay currency).</summary>
    public async Task<List<(string Code, string Name, decimal Amount)>> SalaryComponentsAsync(string domain, string employeeCode, string companyCode, int monthNumber, int calculationYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectMonthlyAgregateSalaryComponentList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@cal_yr", calculationYear);
        cmd.Parameters.AddWithValue("@mon_mm", monthNumber);
        cmd.Parameters.AddWithValue("@emp_code", employeeCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(string, string, decimal)>();
        while (await r.ReadAsync(ct))
        {
            var amount = r.GetOrdinal("cashamt_currcy");
            list.Add((r.GetString(r.GetOrdinal("comp_code")), r.GetString(r.GetOrdinal("comp_name")), r.IsDBNull(amount) ? 0m : r.GetDecimal(amount)));
        }
        return list;
    }

    /// <summary>The deduction lines: SP proc_sal_ded(company, employee, absolute salary month) → (item, amount).</summary>
    public async Task<List<(string Item, decimal Amount)>> DeductionsAsync(string domain, string companyCode, string employeeCode, decimal absoluteMonthSalary, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("proc_sal_ded", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companycode", companyCode);
        cmd.Parameters.AddWithValue("@empcode", employeeCode);
        cmd.Parameters.AddWithValue("@absmonsl", absoluteMonthSalary);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(string, decimal)>();
        while (await r.ReadAsync(ct))
        {
            var amount = r.GetOrdinal("ded_amt");
            list.Add((r.GetString(r.GetOrdinal("item")), r.IsDBNull(amount) ? 0m : r.GetDecimal(amount)));
        }
        return list;
    }

    /// <summary>The bank transfers of the month: SP user_SelectBankTransactionLists → (account, amount) of the first account of the SP's columns.</summary>
    public async Task<List<(string Account, decimal Amount)>> BankTransactionsAsync(string domain, string companyCode, string employeeCode, int calculationYear, int monthNumber, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectBankTransactionLists", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@emp_code", employeeCode);
        cmd.Parameters.AddWithValue("@cal_yr", calculationYear);
        cmd.Parameters.AddWithValue("@mon_mm", monthNumber);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(string, decimal)>();
        while (await r.ReadAsync(ct))
        {
            var account = r.GetOrdinal("bank_acc");
            var amount = r.GetOrdinal("acc_amt");
            list.Add((r.IsDBNull(account) ? "" : r.GetString(account), r.IsDBNull(amount) ? 0m : r.GetDecimal(amount)));
        }
        return list;
    }

    // ---- formats of the legacy pages -------------------------------------------------------------------------------------------------------------------
    /// <summary>String.Format("{0:0,0.00}", x): at least two integer digits with the thousands separator and two decimals (5 → "05.00").</summary>
    public static string Money(decimal x) => x.ToString("0,0.00", Us);

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? "");

    // ---- 7.1 payslip -------------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// PaySlipReport2 → ReportManager.CreateResponsivePaySlipPrint: the payslip of the signed-in member for one month of an income year. Messages instead of the payslip: the month is awaiting final approval,
    /// the month is older than the accessible months, or there is no salary data for it (all plain text, as the legacy). <paramref name="logoUrl"/> = the company logo as an absolute address.
    /// </summary>
    /// <summary>The numbers of one payslip, shared by the HTML page and the PDF so both always show the same figures.</summary>
    public record PayslipData(SalaryMonth Item, string MonthName, int Year, List<(string Name, decimal Amount)> Earnings, List<(string Name, decimal Amount)> Deductions, List<(string Account, decimal Amount)> Banks)
    {
        public decimal TotalEarnings => Earnings.Sum(x => x.Amount);
        public decimal TotalDeduction => Deductions.Sum(x => x.Amount);
        public decimal Net => TotalEarnings - TotalDeduction;
        public string NetInWords => InWords.English(Net.ToString("0.##", Us));
    }

    /// <summary>The payslip numbers, or the legacy message (Data = null) when the month is not shown.</summary>
    public async Task<(PayslipData? Data, string? Message)> PayslipDataAsync(MemberContext who, CompanyInformationModel company, string incomeYear, int monthNumber, CancellationToken ct, bool admin = false)
    {
        var monthName = MonthName(monthNumber);
        var year = CalculationYear(incomeYear, monthNumber);
        if (await MonthGateAsync(who, company, monthName, year, monthNumber, ct, admin) is { } message) return (null, message);
        var item = await SalaryItemAsync(who.Domain, who.EmployeeCode, who.CompanyCode, monthNumber, year, ct);
        if (item is null) return (null, "Sorry, Salary data for the month of " + monthName + "," + year + "  for the income year " + incomeYear + " is not available in the system.");
        var components = await SalaryComponentsAsync(who.Domain, who.EmployeeCode, who.CompanyCode, monthNumber, year, ct);
        var deductions = await DeductionsAsync(who.Domain, who.CompanyCode, who.EmployeeCode, item.AbsoluteMonthSalary, ct);
        var banks = await BankTransactionsAsync(who.Domain, who.CompanyCode, who.EmployeeCode, year, monthNumber, ct);
        return (new PayslipData(item, monthName, year,
            components.Where(c => c.Amount != 0 && c.Code != "55555").Select(c => (c.Name, c.Amount)).ToList(),     // nothing for a zero line, nor for component 55555
            deductions.Where(d => d.Amount != 0).Select(d => (d.Item, d.Amount)).ToList(),
            banks.Where(x => x.Amount > 0).Select(x => (x.Account, x.Amount)).ToList()), null);
    }

    public async Task<MemberReportResult> PayslipAsync(MemberContext who, CompanyInformationModel company, string incomeYear, int monthNumber, string logoUrl, CancellationToken ct, bool admin = false)
    {
        var (data, message) = await PayslipDataAsync(who, company, incomeYear, monthNumber, ct, admin);
        if (data is null) return new MemberReportResult(E(message), true);
        var item = data.Item; var monthName = data.MonthName; var year = data.Year;
        var components = data.Earnings; var deductions = data.Deductions; var banks = data.Banks;
        var totalSalary = data.TotalEarnings; var totalDeduction = data.TotalDeduction;

        var h = new StringBuilder();
        h.Append("<article class=\"payslip\" lang=\"en\">");
        var giz = item.CompanyCode.ToUpperInvariant() == "GIZ";                           // GIZ: a smaller logo and no logo frame, as the legacy
        var hsbc = item.CompanyCode.ToUpperInvariant() == "HSBCBD";
        var logoAttr = giz ? "height=\"40\"" : "style=\"max-height:100px;max-width:100px\"";
        var date = $"<p>Date: {item.PayDate.ToString("MMMM dd, yyyy", Us)}</p>";
        h.Append("<header>");
        h.Append($"<img src=\"{E(logoUrl)}\" alt=\"{E(item.CompanyName)} logo\" {logoAttr} />");
        if (admin)
        {
            // CreateResponsivePaySlip(..., isMember: false): the word CONFIDENTIAL (not for HSBCBD); GIZ left aligned, HSBCBD with the date on its own line, the others centred with the date under the title
            if (!hsbc) h.Append("<p class=\"payslip-confidential\"><strong>CONFIDENTIAL</strong></p>");
            h.Append($"<h3>{E(item.CompanyName)}</h3><p>Payslip<br />{E(monthName)}, {year}</p>");
            if (!hsbc) h.Append(date);
            h.Append("</header>");
            if (hsbc) h.Append(date);
        }
        else
        {
            h.Append($"<h3>{E(item.CompanyName)}</h3><p>Payslip<br />{E(monthName)}, {year}</p>");
            h.Append("</header>");
            h.Append(date);
        }

        h.Append("<table class=\"payslip-employee\"><caption class=\"sr-only\">Employee information</caption><tbody>");
        h.Append($"<tr><th scope=\"row\">Employee Code</th><td>: {E(item.EmployeeCode)}</td><th scope=\"row\">Employee Name</th><td>: {E(item.EmployeeName)}</td></tr>");
        h.Append($"<tr><th scope=\"row\">Designation</th><td>: {E(item.Designation)}</td><th scope=\"row\">Joining Date</th><td>: {item.DateOfJoining.ToString("MMMM dd,yyyy", Us)}</td></tr>");
        h.Append($"<tr><th scope=\"row\">TIN</th><td colspan=\"3\">: {E(item.Tin)}</td></tr>");
        h.Append("</tbody></table>");

        h.Append("<p>Component wise breakdown: </p>");
        const string right = " style=\"text-align:right\"";
        h.Append($"<table class=\"payslip-earnings\"><caption class=\"sr-only\">Earnings</caption><thead><tr><th scope=\"col\">Earnings</th><th scope=\"col\"{right}>{E(item.Currency)}</th></tr></thead><tbody>");
        foreach (var c in components) h.Append($"<tr><th scope=\"row\" style=\"font-weight:normal;text-align:left\">{E(c.Name)}</th><td{right}>{Money(c.Amount)} </td></tr>");
        h.Append($"<tr><th scope=\"row\"{right}>Total Earnings:</th><td{right}><b>{Money(totalSalary)}</b></td></tr></tbody></table>");

        h.Append($"<table class=\"payslip-deductions\"><caption class=\"sr-only\">Deductions</caption><thead><tr><th scope=\"col\">Deduction</th><th scope=\"col\"{right}>{E(item.Currency)}</th></tr></thead><tbody>");
        foreach (var d in deductions) h.Append($"<tr><th scope=\"row\" style=\"font-weight:normal;text-align:left\">{E(d.Name)}</th><td{right}>{Money(d.Amount)} </td></tr>");
        h.Append($"<tr><th scope=\"row\"{right}>Total Deduction:</th><td{right}><b>{Money(totalDeduction)}</b></td></tr></tbody></table>");

        var net = data.Net; var words = data.NetInWords;
        h.Append($"<p><b>Net Payable</b>:&nbsp;&nbsp;<b>{Money(net)}</b></p>");
        h.Append($"<p>[In words: {E(item.Currency)} {E(words)} Only]</p>");

        h.Append("<table class=\"payslip-payment\"><caption class=\"sr-only\">Payment information</caption><thead><tr><th colspan=\"2\" scope=\"colgroup\">Payment Information</th></tr>");
        h.Append($"<tr><th scope=\"col\">Bank Acc. No.</th><th scope=\"col\"{right}>Amount Transferred {E(item.Currency)} </th></tr></thead><tbody>");
        foreach (var b in banks)
            h.Append($"<tr><td>{E(b.Account)}</td><td{right}>{Money(b.Amount)} </td></tr>");
        h.Append("</tbody></table>");
        h.Append("<p>[Software generated Payslip - Signature is not required]</p>");
        h.Append("</article>");
        return new MemberReportResult(h.ToString());
    }
}
