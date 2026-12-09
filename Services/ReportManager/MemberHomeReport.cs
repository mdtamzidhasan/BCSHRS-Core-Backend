using System.Data;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

/// <summary>The buttons of the member home page: Member/REmployeeUI.aspx + Scripts/employee.js (GetMemberReportAccess), one flag per button.</summary>
public record MemberReportAccess(bool Payslip, bool EmployeeDetails, bool InvestmentLetter, bool TaxComputationMonthly, bool TaxComputationYearly, bool PfCertificate, bool SalaryCertificate,
    bool CostToTheCompany, bool OtherReports);

public record MonthOption(int Value, string Text);

/// <summary>Everything the member home page needs when it opens.</summary>
public record MemberHome(List<string> IncomeYears, List<MonthOption> Months, int DefaultMonth, List<string> PfYears, MemberReportAccess Access, string? Notification);

/// <summary>
/// The member home page (Member/REmployeeUI.aspx.cs Page_Load + EmployeeUI.aspx GetMemberReportAccess): the Income Year / Month / PF Year drop-downs, the month the page starts on, which report buttons are shown
/// and the company notification (a message to members whose mobile number is missing or wrong).
/// </summary>
public partial class MemberReportService
{
    /// <summary>The legacy mobile number rule of GetMemberReportAccess.</summary>
    private static readonly Regex MobilePattern = new(@"^(?:\+88|01)?(?:\d{11}|\d{13})$", RegexOptions.Compiled);

    public static bool ValidMobile(string? mobile) => MobilePattern.IsMatch(mobile ?? "");

    /// <summary>CompanyInfoDB.GetInstantMessage: SP GetCompanyMessage, the first row's description; null when the company has no message.</summary>
    public async Task<string?> CompanyMessageAsync(string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetCompanyMessage", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Txt(r, "description") : null;
    }

    /// <summary>
    /// The month the Month list starts on: the latest month of the salary log; when that is the company's current (not yet approved) month, the month before it (January -> December); the first month of the
    /// list when the company has no salary log yet (the legacy cleared the selection).
    /// </summary>
    public static int DefaultMonth(CurrentMonthInfo? latest, int companyCurrentMonth, IReadOnlyList<MonthOption> months)
    {
        var number = 0;
        if (latest is not null)
        {
            if (latest.AbsoluteMonth == companyCurrentMonth)
            {
                var year = companyCurrentMonth / 100;
                number = companyCurrentMonth - year * 100 - 1;
                if (number == 0) number = 12;
            }
            else number = latest.AbsoluteMonth - latest.AbsoluteMonth / 100 * 100;
        }
        var index = number - 1;                                                                        // SelectedIndex = monthNumber - 1
        return index >= 0 && index < months.Count ? months[index].Value : months.Count > 0 ? months[0].Value : 1;
    }

    /// <summary>GetMemberReportAccess: the company switches; the two GIZ employees lose the tax computations and the investment letter. "Other reports" is the PDF switch (the last line of the script wins).</summary>
    public static MemberReportAccess MemberAccess(CompanyInformationModel company, MemberContext who)
    {
        var giz = who.CompanyCode == "GIZ" && (who.EmployeeCode == "92898" || who.EmployeeCode == "261176");
        return new MemberReportAccess(company.CanSeePayslip, company.CanSeeEmployeeDetails, company.CanSeeInvestmentLetter && !giz, company.CanSeeTaxComputationMonthly && !giz,
            company.CanSeeTaxComputationYearly && !giz, company.CanSeePFCertificate, company.CanSeeSalaryCertificate, company.CanSeeCostToTheCompanyReport, company.CanSeePDFReport);
    }

    public async Task<MemberHome> MemberHomeAsync(MemberContext who, CompanyInformationModel company, CancellationToken ct)
    {
        var months = (await _foundation.MonthListAsync(who.Domain, ct)).Select(m => new MonthOption(m.Number, m.Name)).ToList();
        var latest = await _foundation.CurrentMonthAsync(who.Domain, who.CompanyCode, ct);
        var incomeYears = await _foundation.IncomeYearsAsync(who.Domain, company.CompanyCode, ct) ?? [];
        var pfYears = (await _foundation.PfYearsAsync(who.Domain, company.CompanyCode, ct)).Select(p => p.PfYear).ToList();

        string? notification = null;
        var message = await CompanyMessageAsync(who.Domain, company.CompanyCode, ct);
        if (message is not null)
        {
            var employee = await EmployeeDetailsAsync(who.Domain, company.CompanyCode, who.EmployeeCode, ct);       // the legacy failed with a NullReference without an employee row; no notification then
            if (employee is not null && !ValidMobile(employee.Mobile)) notification = message;
        }
        return new MemberHome(incomeYears, months, DefaultMonth(latest, company.CurrentMonth, months), pfYears, MemberAccess(company, who), notification);
    }
}
