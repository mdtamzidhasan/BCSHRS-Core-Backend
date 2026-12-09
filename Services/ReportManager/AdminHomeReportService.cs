using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

public record EmployeeBrief(string Code, string Name, string Designation, string Department);
public record PayslipListRow(string Code, string Name, string Designation, string Department, string CostCenterCode, string MonthName, decimal CalculationYear, string Currency, DateTime PayDate);

/// <summary>
/// Step 7 (admin home page, Member/Employer.aspx): which employees a report is made for. The page offers five scopes — 1 Single Employee, 2 All Employees, 3 Department, 4 Costcenter, 5 Employee Category —
/// and the report buttons call the legacy WebMethods of Employer.aspx.cs with <c>type</c> and <c>value</c>. The stored procedures take the filter as a WHERE-clause TEXT (dynamic SQL); the legacy built it by
/// concatenating the value from the browser (SQL injection). Here the clause has the same shape, but a quote in the value is doubled, so the value can only ever be a text literal.
/// </summary>
public class AdminHomeReportService
{
    private readonly IConfiguration _config;
    public AdminHomeReportService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>A text literal for the dynamic WHERE clause: quotes doubled (the legacy: <c>"s.dept='" + value + "'"</c>).</summary>
    public static string Literal(string? value) => "'" + (value ?? "").Replace("'", "''") + "'";

    /// <summary>
    /// The WHERE clause of one scope. <paramref name="deptColumn"/> / <paramref name="costCenterColumn"/> / <paramref name="categoryColumn"/> are the columns (with the alias the SP expects); null = the scope
    /// is not offered by that WebMethod (the legacy then left the clause empty, so the report is made for ALL employees).
    /// </summary>
    public static string Where(int type, string? value, string? deptColumn, string? costCenterColumn, string? categoryColumn) => type switch
    {
        3 when deptColumn is not null => deptColumn + "=" + Literal(value),
        4 when costCenterColumn is not null => costCenterColumn + "=" + Literal(value),
        5 when categoryColumn is not null => categoryColumn + "=" + Literal(value),
        _ => "",
    };

    /// <summary>
    /// Employer.aspx GetEmployeeList (the employee picker and the list for Employee Details): SP User_SelectEmployeeList, the first 1000 rows ordered by code. Scope 3 = dept, 4 = costcenter_code;
    /// any other scope (also 5, Employee Category) = every employee of the company.
    /// </summary>
    public async Task<List<EmployeeBrief>?> EmployeesAsync(string domain, string companyCode, int type, string? value, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("User_SelectEmployeeList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, "dept", "costcenter_code", null));
        cmd.Parameters.AddWithValue("@SortExpression", "code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 1000);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        var list = new List<EmployeeBrief>();
        while (await r.ReadAsync(ct)) list.Add(new EmployeeBrief(S("code"), S("ename"), S("desig"), S("dept")));
        return list.Count == 0 ? null : list;                                              // the legacy answered null (no rows)
    }

    /// <summary>
    /// Employer.aspx PayrollReportEmployeeList (the page list of the payslip): SP user_SalaryItemEmployee — the employees with salary in the month, ordered by code (an employee with several pay dates /
    /// references appears once per row, as the legacy). Scope 3 = s.dept, 4 = s.costcenter_code, 5 = e.emp_cat. Null when nobody has salary data.
    /// </summary>
    public async Task<List<PayslipListRow>?> PayslipEmployeesAsync(string domain, string companyCode, int type, string? value, int monthNumber, int calculationYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SalaryItemEmployee", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, "s.dept", "s.costcenter_code", "e.emp_cat"));
        cmd.Parameters.AddWithValue("@SortExpression", "e.code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 0);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@IncomeYear", calculationYear);
        cmd.Parameters.AddWithValue("@MON_NUM", monthNumber);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        var list = new List<PayslipListRow>();
        while (await r.ReadAsync(ct))
        {
            var year = r.GetOrdinal("cal_yr"); var pay = r.GetOrdinal("pay_date");
            list.Add(new PayslipListRow(S("code"), S("ename"), S("desig"), S("dept"), S("costcenter_code"), S("mon_name"), r.IsDBNull(year) ? 0 : r.GetDecimal(year), S("currency"), r.IsDBNull(pay) ? DateTime.MinValue : r.GetDateTime(pay)));
        }
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// Employer.aspx PrintPayrollReportEmployeeList (the employees of the "Print" button of the payslip): SP user_MonthlySalaryItemEmployee by the income year TEXT and the month, ordered by emp_code.
    /// Scope 3 = dept, 4 = costcenter_code, 5 = emp_cat. Null when there are no rows.
    /// </summary>
    /// <remarks>The monthly tax computation's Print (PrintTaxComputationMonthly) builds the same list but only knows scope 3 and 4: scope 5 (category) leaves the clause empty = ALL employees (<paramref name="categoryColumn"/> null).</remarks>
    public async Task<List<string>?> MonthlyEmployeeCodesAsync(string domain, string companyCode, int type, string? value, string incomeYear, int monthNumber, CancellationToken ct, string? categoryColumn = "emp_cat")
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_MonthlySalaryItemEmployee", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, "dept", "costcenter_code", categoryColumn));
        cmd.Parameters.AddWithValue("@SortExpression", "emp_code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 0);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@IncomeYear", incomeYear);
        cmd.Parameters.AddWithValue("@MON_NUM", monthNumber);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(r.GetOrdinal("emp_code")));
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// Employer.aspx PrintEmployeeDetails (the employees of the "Print" button of Employee Details): UserManager.GetAllEmployee = the same SP User_SelectEmployeeList (first 1000 by code), but the legacy
    /// built the clause with the alias <c>e.</c> (<c>e.dept</c>, <c>e.costcenter_code</c>, <c>e.emp_cat</c>) that this SP does not have — so for scope 3, 4 and 5 the SP fails with "The multi-part identifier
    /// "e.dept" could not be bound" (a SqlException, HTTP 500 in the legacy). Only "All employees" works. Kept as it is (same to same); <paramref name="alias"/> is the one place to change it.
    /// </summary>
    public async Task<List<string>?> PrintEmployeeCodesAsync(string domain, string companyCode, int type, string? value, CancellationToken ct, string alias = "e.")
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("User_SelectEmployeeList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, alias + "dept", alias + "costcenter_code", alias + "emp_cat"));
        cmd.Parameters.AddWithValue("@SortExpression", "code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 1000);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(r.GetOrdinal("code")));
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// Employer.aspx GetInvestmentLetterEmployeeList / PrintInvestmentLetter (the employees of the investment letter of a scope): SP user_SelectInvestmentLetterEmployeeList, ordered by <c>i.emp_code</c>; scope 3 =
    /// <c>e.dept</c>, 4 = <c>e.costcenter_code</c>, 5 = <c>e.emp_cat</c>. Null when there are no rows (the legacy then failed with a NullReference at .ToList()).
    /// </summary>
    public async Task<List<EmployeeBrief>?> InvestmentEmployeesAsync(string domain, string companyCode, int type, string? value, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectInvestmentLetterEmployeeList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, "e.dept", "e.costcenter_code", "e.emp_cat"));
        cmd.Parameters.AddWithValue("@SortExpression", "i.emp_code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 0);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@IncomeYear", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        var list = new List<EmployeeBrief>();
        while (await r.ReadAsync(ct)) list.Add(new EmployeeBrief(S("emp_code"), S("ename"), S("desig"), S("dept")));
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// Employer.aspx GetYearlyTaxComputationEmployeeList / PrintYearlyTaxComputation (the employees of the yearly tax computation of a scope): SP user_SelectYearlyTaxComputationEmployeeList (employees with a
    /// "Salary/1" row in the income year), ordered by emp_code; scope 3 = dept, 4 = costcenter_code, 5 = emp_cat. Null when there are no rows.
    /// </summary>
    public async Task<List<EmployeeBrief>?> YearlyTaxEmployeesAsync(string domain, string companyCode, int type, string? value, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectYearlyTaxComputationEmployeeList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, "dept", "costcenter_code", "emp_cat"));
        cmd.Parameters.AddWithValue("@SortExpression", "emp_code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 0);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@IncomeYear", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        var list = new List<EmployeeBrief>();
        while (await r.ReadAsync(ct)) list.Add(new EmployeeBrief(S("emp_code"), S("ename"), "", ""));
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// Employer.aspx GetCosttotheCompanyEmployeeList / PrintCosttotheCompany (the employees of the reimbursement report of a scope): SP user_SelectCosttotheCompanyEmployeeList — the employees with a cash amount above 0
    /// in the month, by <c>p.emp_code</c>; scope 3 = <c>e.dept</c>, 4 = <c>e.costcenter_code</c> (these WebMethods do not know scope 5: everybody). Null when nobody has data.
    /// </summary>
    public async Task<List<string>?> CostToTheCompanyEmployeesAsync(string domain, string companyCode, int type, string? value, string incomeYear, int month, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectCosttotheCompanyEmployeeList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, "e.dept", "e.costcenter_code", null));
        cmd.Parameters.AddWithValue("@SortExpression", "p.emp_code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 0);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@IncomeYear", incomeYear);
        cmd.Parameters.AddWithValue("@MonthNo", month);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(r.GetOrdinal("emp_code")));
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// Employer.aspx PFReportEmployeeList / PrintPFReportEmployeeList (the employees of the PF certificate of a scope): SP user_SelectPFReportEmployeeList — the employees with a salary-summary row between the two
    /// absolute months, by <c>s.emp_code</c>; scope 3 = <c>s.dept</c>, 4 = <c>s.costcenter_code</c> (these WebMethods do not know scope 5: everybody). Null when there is nobody.
    /// </summary>
    public async Task<List<EmployeeBrief>?> PfEmployeesAsync(string domain, string companyCode, int type, string? value, int startAbs, int endAbs, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectPFReportEmployeeList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, "s.dept", "s.costcenter_code", null));
        cmd.Parameters.AddWithValue("@SortExpression", "s.emp_code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 0);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@StartAbs", startAbs);
        cmd.Parameters.AddWithValue("@EndAbs", endAbs);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        var list = new List<EmployeeBrief>();
        while (await r.ReadAsync(ct)) list.Add(new EmployeeBrief(S("emp_code"), S("ename"), "", ""));
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// Employer.aspx GetSalaryCertificateEmployeeList / PrintSalaryCertificate (the employees of the salary certificate of a scope): SP user_SelectSalaryCertificateEmployeeList, ordered by <c>c.emp_code</c>; scope 3 =
    /// <c>e.dept</c>, 4 = <c>e.costcenter_code</c> (this WebMethod does not know scope 5: everybody). Null when the SP returns no row.
    /// BUG FIXED (a deliberate deviation from the legacy): the legacy data layer called <c>Read()</c> once to test for rows and then looped on <c>Read()</c> again, so the FIRST employee was never in the list (a scope
    /// with exactly one certificate gave an empty list). Every row of the SP is in the list now.
    /// </summary>
    public async Task<List<string>?> SalaryCertificateEmployeesAsync(string domain, string companyCode, int type, string? value, string incomeYear, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectSalaryCertificateEmployeeList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", Where(type, value, "e.dept", "e.costcenter_code", null));
        cmd.Parameters.AddWithValue("@SortExpression", "c.emp_code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 0);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@IncomeYear", incomeYear);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(r.GetOrdinal("emp_code")));
        return list.Count == 0 ? null : list;
    }
}
