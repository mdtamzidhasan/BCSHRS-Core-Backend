using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.EmployeeJobDB;

/// <summary>What the job-info pages need from the legacy CompanyInformation (ReportManager.GetCompanyInfo): the stored code, the income year, the deduction switches and captions.</summary>
public record JobCompanyInfo(string Code, string? IncomeYear, Dictionary<string, bool> Options, Dictionary<string, string?> Captions);

/// <summary>
/// The read side of the legacy EmployeeController (Member/JobInfoUI.aspx): the current job info of the employees, the earnings and the deductions of an employee.
/// Same stored procedures of the company database, same column handling (EmployeeJobDB.cs, EmployeeController.GetEmployeeDeduction).
/// </summary>
public class EmployeeJobService
{
    private readonly IConfiguration _config;
    public EmployeeJobService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static readonly string[] OptionNames =
        ["opt_ded_loan_gen", "opt_ded_loan_pf", "opt_ded_adv", "opt_ded_pf", "opt_ded_penalty", "opt_ded_absence", "opt_ded_lunch", "opt_ded_transport", "opt_ded_insurance", "opt_ded_oths",
         "opt_ded_1", "opt_ded_2", "opt_ded_3", "opt_ded_4", "opt_ded_5", "opt_ded_6", "opt_ded_7", "opt_ded_8", "opt_ded_9", "opt_ded_10", "opt_ded_11", "opt_ded_12", "opt_ded_13", "opt_ded_14", "opt_ded_15"];

    /// <summary>SP user_CompanyInformationSelectSingleItem (CompanyInfoDB.FillDataRecord: a null column keeps the default false / null).</summary>
    public async Task<JobCompanyInfo?> CompanyInfoAsync(string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_CompanyInformationSelectSingleItem", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@aCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        var options = OptionNames.ToDictionary(n => n, n => !r.IsDBNull(r.GetOrdinal(n)) && r.GetBoolean(r.GetOrdinal(n)));
        var captions = Enumerable.Range(1, 15).ToDictionary(i => $"ded_cap_{i}", i => { var o = r.GetOrdinal($"ded_cap_{i}"); return r.IsDBNull(o) ? null : r.GetString(o); });
        var year = r.GetOrdinal("income_yr");
        return new JobCompanyInfo(r.GetString(r.GetOrdinal("code")), r.IsDBNull(year) ? null : r.GetString(year), options, captions);
    }

    private static decimal Dec(SqlDataReader r, string c) => r.GetDecimal(r.GetOrdinal(c));
    private static string Str(SqlDataReader r, string c) => r.GetString(r.GetOrdinal(c));
    private static string Trimmed(SqlDataReader r, string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o).Trim(); }

    /// <summary>EmployeeJobDB.GetEmployeeList + FillDataRecord (sp_GetEmployeesCurrentJobInfos). Null when there is no row.</summary>
    public async Task<List<Dictionary<string, object?>>?> EmployeesAsync(string domain, string companyCode, string whereClause, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetEmployeesCurrentJobInfos", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", whereClause);
        cmd.Parameters.AddWithValue("@SortExpression", "code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 0);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var list = new List<Dictionary<string, object?>>();
        while (await r.ReadAsync(ct))
        {
            var e = new Dictionary<string, object?>
            {
                ["employeeCode"] = Str(r, "code"), ["employeeName"] = Str(r, "ename"), ["employeeDesignation"] = Str(r, "desig"), ["dept"] = Str(r, "dept"),
                ["jobStatus"] = Str(r, "job_status"), ["employeeCategory"] = Str(r, "emp_cat"), ["wsCode"] = Str(r, "ws_code"), ["wsTYpe"] = Str(r, "ws_type"),
                ["wsName"] = Str(r, "ws_name"), ["jobCode"] = Str(r, "job_code"), ["gradeCategory"] = Trimmed(r, "grade_cat"), ["grade"] = Trimmed(r, "grade"),
                ["gradeStep"] = Trimmed(r, "grade_step"), ["grossSalary"] = Dec(r, "gross_sal"), ["calculatedSalary"] = Dec(r, "cal_gross_salary"),
                ["dedTax"] = Dec(r, "ded_tax"), ["dedLoanGen"] = Dec(r, "ded_loan_gen"), ["dedLoanPf"] = Dec(r, "ded_loan_PF"), ["dedAdvance"] = Dec(r, "ded_adv"),
                ["dedPf"] = Dec(r, "ded_PF"), ["dedOthers"] = Dec(r, "ded_oths"), ["dedPenalty"] = Dec(r, "ded_penalty"), ["dedAbsence"] = Dec(r, "ded_absence"),
                ["dedLaunch"] = Dec(r, "ded_lunch"), ["dedTransport"] = Dec(r, "ded_transport"),
                ["dedInsurance"] = Dec(r, "ded_transport"),                     // legacy copy-paste: DedInsurance is read from ded_transport (kept)
            };
            for (var i = 1; i <= 15; i++) e[$"deduction{i}"] = Dec(r, $"ded_{i}");
            e["companyCode"] = Str(r, "company_code");
            list.Add(e);
        }
        return list;
    }

    /// <summary>EmployeeController.BuildWhereCondition("code", value): the legacy concatenated the typed code into SQL (code LIKE '%value%'); a single quote is doubled here.</summary>
    public static string CodeWhere(string? code) => $"code LIKE '%{(code ?? "").Replace("'", "''")}%'";

    /// <summary>EmployeeJobDB.GetEmployeeEarningList: sp_GetEmployeeEarning. Null when there is no row.</summary>
    public async Task<List<Dictionary<string, object?>>?> EarningsAsync(string domain, string companyCode, string? incomeYear, string? employeeCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetEmployeeEarning", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@incomeYear", (object?)incomeYear ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@empCode", (object?)employeeCode ?? DBNull.Value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var list = new List<Dictionary<string, object?>>();
        while (await r.ReadAsync(ct))
            list.Add(new Dictionary<string, object?>
            {
                ["compCode"] = Str(r, "comp_code"), ["compName"] = Str(r, "comp_name"), ["cashAmount"] = Dec(r, "cash_amt"), ["nonCash"] = Str(r, "noncash"),
                ["nonCashAmount"] = Dec(r, "noncash_amt"), ["remarks"] = Str(r, "RMK"), ["monthly"] = r.GetBoolean(r.GetOrdinal("monthly")),
                ["companyCode"] = companyCode, ["empCode"] = employeeCode,
            });
        return list;
    }

    /// <summary>EmployeeController.GetEmployeeDeduction: the deduction amounts of the employee with the company's captions and switches.</summary>
    public async Task<Dictionary<string, object?>> DeductionAsync(string domain, JobCompanyInfo company, string? code, CancellationToken ct)
    {
        var e = (await EmployeesAsync(domain, company.Code, CodeWhere(code), ct))?.FirstOrDefault()
                ?? throw new NullReferenceException("Object reference not set to an instance of an object.");        // legacy: FirstOrDefault() null -> NullReference
        object? D(string k) => e[k];
        var d = new Dictionary<string, object?>
        {
            ["empCode"] = code, ["companyCode"] = company.Code,
            ["deductionTax"] = "Tax", ["ded_tax"] = D("dedTax"), ["optionDeductionTax"] = true,
            ["deductionLoanGeneral"] = "Loan", ["ded_loan_gen"] = D("dedLoanGen"), ["optionDeductionLoanGeneral"] = company.Options["opt_ded_loan_gen"],
            ["deductionLoanPF"] = "Loan/PF", ["ded_loan_PF"] = D("dedLoanPf"), ["optionDeductionLoanPF"] = company.Options["opt_ded_loan_pf"],
            ["deductionAdvance"] = "Adv", ["ded_adv"] = D("dedAdvance"), ["optionDeductionAdvance"] = company.Options["opt_ded_adv"],
            ["deductionPF"] = "PF", ["ded_PF"] = D("dedPf"), ["optionDeductionPF"] = company.Options["opt_ded_pf"],
            ["deductionPenalty"] = "Penalty", ["ded_penalty"] = D("dedPenalty"), ["optionDeductionPenalty"] = company.Options["opt_ded_penalty"],
            ["deductionAbsence"] = "Absence", ["ded_absence"] = D("dedAbsence"), ["optionDeductionAbsence"] = company.Options["opt_ded_absence"],
            ["deductionLunch"] = "Lunch", ["ded_lunch"] = D("dedLaunch"), ["optionDeductionLunch"] = company.Options["opt_ded_lunch"],
            ["deductionTransport"] = "Transport", ["ded_transport"] = D("dedTransport"), ["optionDeductionTransport"] = company.Options["opt_ded_transport"],
            ["deductionInsurance"] = "Insurance", ["ded_insurance"] = D("dedInsurance"), ["optionDeductionInsurance"] = company.Options["opt_ded_insurance"],
        };
        for (var i = 1; i <= 15; i++)
        {
            d[$"deduction{i}"] = company.Captions[$"ded_cap_{i}"];
            d[$"ded_{i}"] = D($"deduction{i}");
            d[$"optionDeduction{i}"] = company.Options[$"opt_ded_{i}"];
        }
        d["deductionOthers"] = "Others"; d["ded_oths"] = D("dedOthers"); d["optionDeductionOthers"] = company.Options["opt_ded_oths"];
        return d;
    }
}
