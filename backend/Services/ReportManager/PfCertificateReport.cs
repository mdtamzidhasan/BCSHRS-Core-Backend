using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

/// <summary>The opening balances of the PF year (SP GetEmployeePFBalance, PF_BALANCE): a NULL amount is 0.</summary>
public record PfBalance(decimal CompanyPrincipal, decimal EmployeePrincipal, decimal CompanyProfit, decimal EmployeeProfit);

/// <summary>One monthly subscription (SP GetEmployerPFContributions): the month and the HALF of the PF deduction of the month (the company puts in the same amount).</summary>
public record PfContributionLine(string MonthName, int CalculationYear, decimal Amount);

/// <summary>The PF loan of the employee up to the month (SP proc_pfloan_status / proc_pfloan_status_new).</summary>
public record PfLoan(decimal Amount, decimal Interest, decimal Recovered);

/// <summary>The employee as the PF certificate prints him / her (SP user_SelectEmployeeDetailsSingleItem): the designation is printed whole, and the PF rejoin data decide the start of the statement.</summary>
public record PfEmployee(string Code, string Name, string Designation, DateTime JoinDate, string Tin, bool Rejoinee, DateTime RejoinDate);

/// <summary>The months a PF certificate covers: the starting and the closing calendar year of the PF year and the absolute months (yyyymm) of its first and last month.</summary>
public record PfPeriod(string StartingYear, string ClosingYear, int StartMonth, int EndMonth);

/// <summary>
/// Step 7.7 / A7: the PF certificate ("PF  Reports" button) — member (EmployeePFCertificate2), admin single (EmployeePFCertificate1) and the admin list / "Print" (PFReportEmployeeList, PrintPFReportEmployeeList). All
/// call ReportManager.CreateResponsivePFCertificate (the HSBC variants and the older CreatePFCertificate are not used by these pages). Same loaders and rules, ported one to one.
/// </summary>
public partial class MemberReportService
{
    public const string NoPfPermission = "Sorry, You have not enough permission to read Profident Fund data.";
    public const string NoPfPermissionAdmin = "Sorry, You have not enough permission to read Porfident Fund data.";          // the legacy admin page spelled it so when the role had the row but no CanRead
    public const string NoPfAccess = "You don't have access to view your pf certificate. Please contact your HR or payroll contact point at BCS.";
    public const string PfNoData = "No data found for this period.";
    public static string PfNotProcessed(string monthName, string pfYear) => "Sorry,  " + monthName + "," + pfYear + " has not been yet  processed .PF Balance for this month will be available after payroll processing.";

    // ---- the period (pure) ------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// The months of the certificate. A PF year with a dash ("2012-2013") closes in its second year for the months January - June and in its first year from July (the legacy rule, whatever the PF year's own start
    /// month); a PF year without a dash ("2015") is one calendar year. The statement starts at the PF year's start month of the starting year.
    /// </summary>
    public static PfPeriod PfPeriodOf(string pfYearText, int monthNumber, int pfYearStartMonth)
    {
        string starting, closing;
        if (pfYearText.Contains('-'))
        {
            var parts = pfYearText.Split('-');
            starting = parts[0];
            closing = monthNumber < 7 ? parts[1] : parts[0];
        }
        else { starting = pfYearText; closing = pfYearText; }
        return new PfPeriod(starting, closing, Convert.ToInt32(starting, CultureInfo.InvariantCulture) * 100 + pfYearStartMonth, Convert.ToInt32(closing, CultureInfo.InvariantCulture) * 100 + monthNumber);
    }

    /// <summary>The closing balance of one column: opening principal + opening interest + the subscriptions + the interest allocated - half of the withdrawals (the legacy also had an unused withheld balance and deposit, always 0).</summary>
    public static decimal PfClosing(decimal openingPrincipal, decimal openingInterest, decimal subscriptions, decimal interest, decimal withdrawn) =>
        openingPrincipal + openingInterest + subscriptions + interest - withdrawn / 2;

    // ---- loaders (PFDB, EmployeeDB) ----------------------------------------------------------------------------------------------------------------------
    /// <summary>PFDB.GetCurrentYear(company, year) (SP GetSelectedPFYear): null when the company has no such PF year (the legacy then failed with a NullReference).</summary>
    public async Task<PfYearInfo?> PfYearAsync(string domain, string companyCode, string pfYear, CancellationToken ct) =>
        await FirstAsync(domain, "GetSelectedPFYear", c => { c.Parameters.AddWithValue("@pfYear", pfYear); c.Parameters.AddWithValue("@companyCode", companyCode); },
            r => new PfYearInfo(Txt(r, "PFYear"), Convert.ToInt32(r["StartMonth"], CultureInfo.InvariantCulture), Convert.ToInt32(r["EndMonth"], CultureInfo.InvariantCulture)), ct);

    /// <summary>PFDB.GetPFAccountName (SP GetPFAccountName): the LAST row's name, empty when there is none.</summary>
    public async Task<string> PfAccountNameAsync(string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetPFAccountName", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var name = "";
        while (await r.ReadAsync(ct)) name = Txt(r, "pf_account_name");
        return name;
    }

    /// <summary>PFDB.GetPFWithdrawLists: the withdrawals of the employee between two absolute months (the legacy built the SQL with the values in quotes; here parameters of the same text type).</summary>
    public async Task<decimal> PfWithdrawnAsync(string domain, string companyCode, string employeeCode, int startMonth, int endMonth, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("select isnull(SUM(Amount),0) as total from PF_WITHDRAL where CompanyCode=@company and EmployeeCode=@employee and AbsMonYear between @start and @end", conn);
        cmd.Parameters.AddWithValue("@company", companyCode);
        cmd.Parameters.AddWithValue("@employee", employeeCode);
        cmd.Parameters.AddWithValue("@start", startMonth.ToString(CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@end", endMonth.ToString(CultureInfo.InvariantCulture));
        var o = await cmd.ExecuteScalarAsync(ct);
        return o is null or DBNull ? 0m : Convert.ToDecimal(o, CultureInfo.InvariantCulture);
    }

    /// <summary>PFDB.GetPFBalance (SP GetEmployeePFBalance): the opening balances of the PF year; null when the employee has no row.</summary>
    public async Task<PfBalance?> PfBalanceAsync(string domain, string companyCode, string employeeCode, string pfYear, CancellationToken ct) =>
        await FirstAsync(domain, "GetEmployeePFBalance", c => { c.Parameters.AddWithValue("@pfYear", pfYear); c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@empCode", employeeCode); },
            r => new PfBalance(Dec(r, "CompanyPrincipal"), Dec(r, "EmployeePrincipal"), Dec(r, "CompanyProfit"), Dec(r, "EmployeeProfit")), ct);

    /// <summary>EmployeeDB.GetItemForPFRejoin: the employee with the PF rejoin flag and date; null when the employee does not exist.</summary>
    public async Task<PfEmployee?> PfEmployeeAsync(string domain, string companyCode, string employeeCode, CancellationToken ct) =>
        await FirstAsync(domain, "user_SelectEmployeeDetailsSingleItem", c => { c.Parameters.AddWithValue("@company_code", companyCode); c.Parameters.AddWithValue("@employee_code", employeeCode); },
            r =>
            {
                var rejoinee = r.GetOrdinal("pf_rejoinee");
                var rejoinDate = r.GetOrdinal("pf_rejoin_date");
                var join = r.GetOrdinal("join_date");
                return new PfEmployee(Txt(r, "code"), Txt(r, "ename"), Txt(r, "desig"), r.IsDBNull(join) ? DateTime.MinValue : r.GetDateTime(join), Txt(r, "TIN"),
                    !r.IsDBNull(rejoinee) && r.GetBoolean(rejoinee), r.IsDBNull(rejoinDate) ? DateTime.MinValue : r.GetDateTime(rejoinDate));
            }, ct);

    /// <summary>PFDB.GetEmployeePFContr (SP GetEmployerPFContributions): the monthly subscriptions (half of the PF deduction) between two absolute months, by month; empty when there are none.</summary>
    public async Task<List<PfContributionLine>> PfContributionsAsync(string domain, string companyCode, string employeeCode, int startMonth, int endMonth, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetEmployerPFContributions", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@startMonth", startMonth);
        cmd.Parameters.AddWithValue("@endMonth", endMonth);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<PfContributionLine>();
        while (await r.ReadAsync(ct)) list.Add(new PfContributionLine(Txt(r, "mon_name"), Convert.ToInt32(Dec(r, "cal_yr")), Dec(r, "ded_amt")));
        return list;
    }

    /// <summary>PFDB.GetInterestForComapny / GetInterestForEmployee (SP GetInterestForCompany / GetInterestForEmployee): the interest allocated between two absolute months; the first column of the first row.</summary>
    public async Task<decimal> PfInterestAsync(string domain, string companyCode, string employeeCode, int startMonth, int endMonth, bool company, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(company ? "GetInterestForCompany" : "GetInterestForEmployee", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", employeeCode);
        cmd.Parameters.AddWithValue("@startMonth", startMonth);
        cmd.Parameters.AddWithValue("@endMonth", endMonth);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) && !r.IsDBNull(0) ? Convert.ToDecimal(r.GetValue(0), CultureInfo.InvariantCulture) : 0m;
    }

    /// <summary>PFDB.GetPfLoanStatus: the company databases BCSHRS1, BCSHRS3 and BCSHRS4 use proc_pfloan_status, every other one proc_pfloan_status_new; null when the employee has no PF loan.</summary>
    public async Task<PfLoan?> PfLoanAsync(string domain, string companyCode, string employeeCode, int endMonth, DateTime date, CancellationToken ct) =>
        await FirstAsync(domain, domain is "BCSHRS1" or "BCSHRS3" or "BCSHRS4" ? "proc_pfloan_status" : "proc_pfloan_status_new",
            c => { c.Parameters.AddWithValue("@companycode", companyCode); c.Parameters.AddWithValue("@empcode", employeeCode); c.Parameters.AddWithValue("@abs_mon_sl", endMonth); c.Parameters.AddWithValue("@date1", date); },
            r => new PfLoan(Dec(r, "amount"), Dec(r, "interest"), Dec(r, "recov")), ct);

    // ---- the report ----------------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// The PF certificate of one employee: the document, or the legacy message ("not yet processed" / "No data found for this period."). <paramref name="pfYearText"/> is the PF year as the page's list has it ("2012-2013"
    /// or "2015"); <paramref name="monthNumber"/> the month of the statement. A PF year the company does not have, a missing employee or a company without a current month fail as the legacy (NullReference).
    /// </summary>
    public async Task<(ReportDocument? Document, string? Message)> PfCertificateAsync(string domain, string companyCode, string companyName, string employeeCode, string pfYearText, int monthNumber, string? logoUrl, byte[]? logoBytes, CancellationToken ct)
    {
        var npe = () => new NullReferenceException("Object reference not set to an instance of an object.");
        var monthName = MonthName(monthNumber);
        var year = await PfYearAsync(domain, companyCode, pfYearText, ct) ?? throw npe();
        var description = await PfAccountNameAsync(domain, companyCode, ct);
        var startMonthName = MonthName(year.StartMonth);
        var period = PfPeriodOf(pfYearText, monthNumber, year.StartMonth);
        var startMonth = period.StartMonth;
        var endMonth = period.EndMonth;
        var current = await _foundation.CurrentMonthAsync(domain, companyCode, ct) ?? throw npe();

        var withdrawn = await PfWithdrawnAsync(domain, companyCode, employeeCode, startMonth, endMonth, ct);
        if (endMonth > current.AbsoluteMonth) return (null, PfNotProcessed(monthName, period.ClosingYear));

        decimal openCompanyContribution = 0, openEmployeeContribution = 0, openCompanyInterest = 0, openEmployeeInterest = 0;
        var balance = await PfBalanceAsync(domain, companyCode, employeeCode, pfYearText, ct);
        if (balance is not null)
        {
            openCompanyContribution = balance.CompanyPrincipal; openEmployeeContribution = balance.EmployeePrincipal;
            openCompanyInterest = balance.CompanyProfit; openEmployeeInterest = balance.EmployeeProfit;
        }

        var employee = await PfEmployeeAsync(domain, companyCode, employeeCode, ct) ?? throw npe();
        if (employee.Rejoinee)
        {
            var rejoin = employee.RejoinDate.Year * 100 + employee.RejoinDate.Month;
            if (rejoin >= startMonth && rejoin <= endMonth)
            {
                startMonth = rejoin;                                                                         // the statement starts at the rejoin month, with nothing carried over
                openCompanyContribution = openEmployeeContribution = openCompanyInterest = openEmployeeInterest = 0;
            }
            if (rejoin >= endMonth) return (null, PfNoData);
        }
        var lines = await PfContributionsAsync(domain, companyCode, employeeCode, startMonth, endMonth, ct);
        var companyInterest = await PfInterestAsync(domain, companyCode, employeeCode, startMonth, endMonth, true, ct);
        var employeeInterest = await PfInterestAsync(domain, companyCode, employeeCode, startMonth, endMonth, false, ct);

        var rows = new List<IReadOnlyList<string>>();
        rows.Add([$"Opening balance as at 01  {startMonthName} {period.StartingYear}", Money(openEmployeeContribution), Money(openCompanyContribution), Money(openEmployeeContribution + openCompanyContribution)]);
        rows.Add([$"Opening Interest balance as at 01 {startMonthName} {period.StartingYear}", Money(openEmployeeInterest), Money(openCompanyInterest), Money(openCompanyInterest + openEmployeeInterest)]);
        decimal subscriptions = 0;
        foreach (var l in lines)
        {
            subscriptions += l.Amount;
            rows.Add([$"Subscription for the {l.MonthName} {l.CalculationYear}", Money(l.Amount), Money(l.Amount), Money(l.Amount + l.Amount)]);
        }
        rows.Add([$"Interest Allocated during the year {period.ClosingYear}", Money(employeeInterest), Money(companyInterest), Money(employeeInterest + companyInterest)]);
        if (withdrawn > 0) rows.Add(["Withdraw", "(" + Money(withdrawn / 2) + ")", "(" + Money(withdrawn / 2) + ")", "(" + Money(withdrawn) + ")"]);
        var own = PfClosing(openEmployeeContribution, openEmployeeInterest, subscriptions, employeeInterest, withdrawn);
        var company = PfClosing(openCompanyContribution, openCompanyInterest, subscriptions, companyInterest, withdrawn);
        rows.Add([$"Closing Balance as of {monthName} {period.ClosingYear}", Money(own), Money(company), Money(own + company)]);

        var blocks = new List<DocBlock>
        {
            new DocLogoHeader(companyName, [description, $"As of {monthName},{period.ClosingYear}"], logoUrl, logoBytes),
            new DocInfo(
            [
                ("Employee Code", employee.Code, "Employee Name", employee.Name),
                ("Designation", employee.Designation, "Joining Date", employee.JoinDate.ToString("MMMM dd, yyyy", Us)),
                ("TIN", employee.Tin, null, null),
            ], "Employee information"),
            new DocGrid("PF statement", ["Particulars", "Own Subscription Taka", "Company's Contribution Taka", "Total Taka"], [false, true, true, true], rows, null, RowHeader: 0, Widths: [3.2f, 1.3f, 1.5f, 1.3f]),
        };

        // the PF loan, when the employee has one
        var loan = await PfLoanAsync(domain, companyCode, employeeCode, endMonth, new DateTime(Convert.ToInt32(period.ClosingYear, CultureInfo.InvariantCulture), monthNumber, 1), ct);
        if (loan is not null)
        {
            var recoverable = loan.Amount + loan.Interest;
            blocks.Add(new DocGrid("PF loan", ["Loan Amount Taka", "Interest Taka", "Recoverable Taka", "Recovered Taka", "Balance Taka"], [true, true, true, true, true],
                [[Money(loan.Amount), Money(loan.Interest), Money(recoverable), Money(loan.Recovered), Money(recoverable - loan.Recovered)]], null, RowHeader: -1));
        }
        blocks.Add(new DocSpace(2));
        blocks.Add(new DocMessage("Payment of Company contribution and its profit during final settlement is subject to service duration as per PF rules.", Center: true));
        blocks.Add(new DocSpace(1));
        blocks.Add(new DocMessage("Note:This is  system processed statement and does not require any signatue.", Center: true));

        return (new ReportDocument($"PF Certificate {monthName} {period.ClosingYear} - {employee.Name}", companyName, "PF Certificate", blocks), null);
    }

    /// <summary>The certificate or, instead of it, the legacy message as a page of its own (the scope print).</summary>
    public async Task<ReportDocument> PfCertificatePageAsync(string domain, string companyCode, string companyName, string employeeCode, string pfYearText, int monthNumber, string? logoUrl, byte[]? logoBytes, CancellationToken ct)
    {
        var (doc, message) = await PfCertificateAsync(domain, companyCode, companyName, employeeCode, pfYearText, monthNumber, logoUrl, logoBytes, ct);
        return doc ?? new ReportDocument("PF Certificate " + pfYearText, companyName, "PF Certificate", [new DocMessage(message ?? "")]);
    }
}
