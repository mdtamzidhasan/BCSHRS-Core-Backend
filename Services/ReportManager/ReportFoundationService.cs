using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

/// <summary>The legacy BusinessEntities.CompanyInformation (the Session["UserCompanyInfo"] object) as every report needs it.</summary>
public class CompanyInformationModel
{
    public string CompanyCode { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string DomainName { get; set; } = "";
    public int CompanyProfileId { get; set; }
    public string CompanyGroupName { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Fax { get; set; } = "";
    public string Email { get; set; } = "";
    public string? CurrentIncomeYear { get; set; }
    public int IncomeYearStartMonth { get; set; }
    public int CurrentMonth { get; set; }
    public bool CanSeeLoanTaxReport { get; set; }
    public bool CanSeePayslip { get; set; }
    public bool CanSeeEmployeeDetails { get; set; }
    public bool CanSeeInvestmentLetter { get; set; }
    public bool CanSeeTaxComputationMonthly { get; set; }
    public bool CanSeeTaxComputationYearly { get; set; }
    public bool CanSeePFReport { get; set; }
    public bool CanSeePFCertificate { get; set; }
    public bool CanSeeSalaryCertificate { get; set; }
    public bool CanSeeCostToTheCompanyReport { get; set; }
    public bool CanSeePDFReport { get; set; }
    public bool CanExcludingPF { get; set; }
    public string? ValidFromString { get; set; }
    public string? ValidToString { get; set; }
    public string? CapPenalty { get; set; }
    public string? CapAbsence { get; set; }
    public string? CapLunch { get; set; }
    public string? CapTransport { get; set; }
    public string? CapInsurance { get; set; }
    public int NoofMonth { get; set; }
    public string? LogoImagePath { get; set; }
    /// <summary>opt_ded_loan_gen ... opt_ded_15 (a null column = false).</summary>
    public Dictionary<string, bool> Options { get; set; } = new();
    /// <summary>ded_cap_1 ... ded_cap_15 (a null column = null).</summary>
    public Dictionary<string, string?> Captions { get; set; } = new();
}

public record CurrentMonthInfo(int AbsoluteMonth, int MonthRemaining);
public record CodeName(string Name, string Code);
public record PfYearInfo(string PfYear, int StartMonth, int EndMonth);
public record RoleReportAccess(int Id, Guid RoleId, int WebReportId, string? Module, bool CreateSelect, bool ReportSelect, bool UpdateSelect, bool DeleteSelect, string? ReportName, string? Action);

/// <summary>
/// The shared base of every report (step 5.0): what the legacy kept in Session["UserCompanyInfo"] and what the report selection page (Member/SalarySheetReport.aspx)
/// loaded when it opened. Same stored procedures / queries of the company database, same column handling.
/// </summary>
public class ReportFoundationService
{
    private readonly IConfiguration _config;
    public ReportFoundationService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static readonly string[] OptionNames =
        ["opt_ded_loan_gen", "opt_ded_loan_pf", "opt_ded_adv", "opt_ded_pf", "opt_ded_penalty", "opt_ded_absence", "opt_ded_lunch", "opt_ded_transport", "opt_ded_insurance", "opt_ded_oths",
         "opt_ded_1", "opt_ded_2", "opt_ded_3", "opt_ded_4", "opt_ded_5", "opt_ded_6", "opt_ded_7", "opt_ded_8", "opt_ded_9", "opt_ded_10", "opt_ded_11", "opt_ded_12", "opt_ded_13", "opt_ded_14", "opt_ded_15"];

    // ---- Session["UserCompanyInfo"]: ReportManager.GetCompanyInfo -> CompanyInfoDB.GetCompanyInfo -> FillDataRecordForItem --------------------------------
    /// <summary>
    /// SP user_CompanyInformationSelectSingleItem(@aCode). Columns the legacy read WITHOUT a null check (text columns, no_of_month) are tolerant here: a null is "" / 0
    /// (in the legacy such a company failed at login with a NullReference). The domain and the company profile id come from the admin's token (the legacy set them at login).
    /// </summary>
    public async Task<CompanyInformationModel?> GetCompanyAsync(string domain, string companyCode, int companyProfileId, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_CompanyInformationSelectSingleItem", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@aCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;

        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }          // the legacy GetString threw on a null (the company could not even log in); a null is "" here
        bool B(string c) { var o = r.GetOrdinal(c); return !r.IsDBNull(o) && r.GetBoolean(o); }       // the legacy guarded these with a DBNull check (null = false)
        var year = r.GetOrdinal("income_yr"); var start = r.GetOrdinal("accyr_start_mon"); var cur = r.GetOrdinal("current_month");

        var c = new CompanyInformationModel
        {
            CompanyCode = S("code"), CompanyName = S("cname"), Address = S("addr"), Phone = S("phone"), Fax = S("fax"), Email = S("email"), CompanyGroupName = S("company_group"),
            DomainName = domain, CompanyProfileId = companyProfileId,
            CurrentIncomeYear = r.IsDBNull(year) ? null : r.GetString(year),
            IncomeYearStartMonth = r.IsDBNull(start) ? 0 : Convert.ToInt32(r.GetDecimal(start)),
            CurrentMonth = r.IsDBNull(cur) ? 0 : r.GetInt32(cur),
            CanSeeLoanTaxReport = B("loan_tax_report"), CanSeePayslip = B("payslip"), CanSeeEmployeeDetails = B("employee_details"), CanSeeInvestmentLetter = B("investment_letter"),
            CanSeeTaxComputationMonthly = B("tax_computation_monthly"), CanSeeTaxComputationYearly = B("tax_computation_yearly"), CanSeePFReport = B("pf_report"),
            CanSeePFCertificate = B("pf_certificate"), CanSeeCostToTheCompanyReport = B("costtothecompany"), CanSeeSalaryCertificate = B("salary_certificate"),
            CanSeePDFReport = B("pdf"), CanExcludingPF = B("recognized_pf"),
            ValidFromString = S("valid_from"), ValidToString = S("valid_to"),
            CapPenalty = S("cap_penalty"), CapAbsence = S("cap_absence"), CapLunch = S("cap_lunch"), CapTransport = S("cap_transport"), CapInsurance = S("cap_insurance"),
            NoofMonth = r.IsDBNull(r.GetOrdinal("no_of_month")) ? 0 : r.GetInt32(r.GetOrdinal("no_of_month")), LogoImagePath = S("logo_image_path"),
        };
        foreach (var n in OptionNames) c.Options[n] = B(n);
        for (var i = 1; i <= 15; i++) { var o = r.GetOrdinal($"ded_cap_{i}"); c.Captions[$"ded_cap_{i}"] = r.IsDBNull(o) ? null : r.GetString(o); }
        return c;
    }

    // ---- the loaders of Member/SalarySheetReport.aspx ------------------------------------------------------------------------------------------------------
    /// <summary>ReportManager.GetList: SP user_SelectIncomeYearList(@company_code) -> income_yr (null when no row).</summary>
    public async Task<List<string>?> IncomeYearsAsync(string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectIncomeYearList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(r.GetOrdinal("income_yr")));
        return list;
    }

    private async Task<List<CodeName>> NamedAsync(string domain, string sql, string nameColumn, string codeColumn, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@company", companyCode);               // the legacy concatenated the code into the text; here it is a parameter
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<CodeName>();
        while (await r.ReadAsync(ct)) list.Add(new CodeName(r.GetString(r.GetOrdinal(nameColumn)), r.GetString(r.GetOrdinal(codeColumn))));
        return list;
    }

    /// <summary>SalarySheetDB.GetDivision: select div_name, div_code from adm_divisions order by 1.</summary>
    public Task<List<CodeName>> DivisionsAsync(string domain, string companyCode, CancellationToken ct) =>
        NamedAsync(domain, "select div_name,div_code from adm_divisions where company_code=@company order by 1", "div_name", "div_code", companyCode, ct);

    /// <summary>SalarySheetDB.GetLocation: select branch_name, branch_code from adm_branches order by branch_code.</summary>
    public Task<List<CodeName>> LocationsAsync(string domain, string companyCode, CancellationToken ct) =>
        NamedAsync(domain, "select branch_name,branch_code from adm_branches where company_code=@company order by branch_code", "branch_name", "branch_code", companyCode, ct);

    /// <summary>SalarySheetDB.GetCostCenter: select name, code from cost_centers order by 1.</summary>
    public Task<List<CodeName>> CostCentersAsync(string domain, string companyCode, CancellationToken ct) =>
        NamedAsync(domain, "select name,code from cost_centers where company_code=@company order by 1", "name", "code", companyCode, ct);

    /// <summary>SalarySheetDB.GetDepartments: select dept_name as divDept, dept_code from adm_depts order by 1 (the company code is a parameter here, the legacy concatenated it).</summary>
    public Task<List<CodeName>> DepartmentsAsync(string domain, string companyCode, CancellationToken ct) =>
        NamedAsync(domain, "select dept_name as divDept,dept_code from adm_depts where company_code=@company order by 1", "divDept", "dept_code", companyCode, ct);

    /// <summary>IncomeYearDB.GetList(UserCompanyInfo): SP user_MonthGetList -> (mon_yr = the month number, mon_name); the home page's Month drop-down (value MonthYear, text MonthName).</summary>
    public async Task<List<(int Number, string Name)>> MonthListAsync(string domain, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_MonthGetList", conn) { CommandType = System.Data.CommandType.StoredProcedure };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(int, string)>();
        while (await r.ReadAsync(ct)) list.Add((r.GetInt32(r.GetOrdinal("mon_yr")), r.GetString(r.GetOrdinal("mon_name"))));
        return list;
    }

    /// <summary>PFDB.GetPFYearList: SP GetPFYears -> the PF years of the company (newest first) with their start and end month.</summary>
    public async Task<List<PfYearInfo>> PfYearsAsync(string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetPFYears", conn) { CommandType = System.Data.CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<PfYearInfo>();
        while (await r.ReadAsync(ct)) list.Add(new PfYearInfo(r.GetString(r.GetOrdinal("PFYear")), r.GetInt32(r.GetOrdinal("StartMonth")), r.GetInt32(r.GetOrdinal("EndMonth"))));
        return list;
    }

    /// <summary>ReportManager.GetCurrentMonth: SP user_SelectCurrentMonth — the latest month of the salary log (not the company's current_month column).</summary>
    public async Task<CurrentMonthInfo?> CurrentMonthAsync(string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectCurrentMonth", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new CurrentMonthInfo(Convert.ToInt32(r.GetDecimal(r.GetOrdinal("absoluteMonth"))), Convert.ToInt32(r.GetDecimal(r.GetOrdinal("MonthRemaining"))))
            : null;
    }

    /// <summary>SalarySheetDB.GetCurrencyList: the currencies of the salary log between two absolute months (the page asks for the current month only).</summary>
    public async Task<List<string>> CurrenciesAsync(string domain, string companyCode, int absStart, int absEnd, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("Select distinct currency from PR_EMP_SAL_LOG_SUM where company_code=@companycode and abs_mon_SL>=@absmonsl and abs_mon_SL<=@absmonsl_2", conn);
        cmd.Parameters.AddWithValue("@companycode", companyCode);
        cmd.Parameters.AddWithValue("@absmonsl", absStart);
        cmd.Parameters.AddWithValue("@absmonsl_2", absEnd);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(r.GetOrdinal("currency")));
        return list;
    }
}

/// <summary>The period rule of the report selection page (SalarySheetReport.aspx.cs LoadCurrentDate / CalculateLimit).</summary>
public static class ReportPeriod
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>LoadCurrentDate: the current month as the first day, and the "MMM-yyyy" text the page puts in both date boxes.</summary>
    public static (DateTime CurrentDate, string Label) Current(int absoluteMonth)
    {
        var year = absoluteMonth / 100;
        var date = new DateTime(year, absoluteMonth - year * 100, 1);
        return (date, date.ToString("MMM-yyyy", Us));
    }

    /// <summary>
    /// CalculateLimit: the company shows only the last NoofMonth months. limit = current month - (NoofMonth - 1) months; a start before the limit becomes the limit;
    /// an end before the limit becomes the current month. (Legacy quirks kept: NoofMonth = 0 moves the limit one month PAST the current month.)
    /// </summary>
    public static (DateTime Start, DateTime End) CalculateLimit(DateTime start, DateTime end, DateTime currentMonth, int noOfMonth)
    {
        var limit = currentMonth.AddMonths(-(noOfMonth - 1));
        if (limit > start) start = limit;
        if (limit > end) end = currentMonth;
        return (start, end);
    }

    /// <summary>The "MMM-yyyy" (or any date) text of the page, read with Convert.ToDateTime (en-US).</summary>
    public static DateTime Parse(string text) => Convert.ToDateTime(text, Us);
}
