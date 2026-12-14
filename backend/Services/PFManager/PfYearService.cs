using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.PFManager;

public record PfYearRow(string PfYear, int StartMonth, int EndMonth);

/// <summary>The five amounts of an employee's PF balance (the PF_BALANCE columns the next-year routine writes).</summary>
public record PfBalanceAmounts(decimal CompanyPrincipal, decimal EmployeePrincipal, decimal CompanyProfit, decimal EmployeeProfit);

/// <summary>
/// Step 9.1: PFReport/PFYearUI.aspx (menus "Create PF Year" 49 and "PF Year" 51 open this same page). Legacy: PFManager -> PFDB.
///   Page_Load           GetPFCurrentYear(company)            SP GetCurrentPFYear (the greatest PFYear text of the company)
///   "Create PF Year"    CreateNewPFYear                      INSERT INTO PF_YEAR (shown only when the company has no PF year)
///   "Create Next Year"  btnNextYear_Click                    the next PF year and a PF_BALANCE row for every employee, all in one transaction
/// </summary>
public class PfYearService
{
    private readonly IConfiguration _config;
    public PfYearService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static PfYearRow ReadYear(SqlDataReader r) =>
        new(r.GetString(r.GetOrdinal("PFYear")), r.IsDBNull(r.GetOrdinal("StartMonth")) ? 0 : r.GetInt32(r.GetOrdinal("StartMonth")), r.IsDBNull(r.GetOrdinal("EndMonth")) ? 0 : r.GetInt32(r.GetOrdinal("EndMonth")));

    /// <summary>GetCurrentPFYear: the company's PF year with the greatest text (a string comparison, as the legacy SP), or null when it has none. The first row, as the legacy reader.</summary>
    public async Task<PfYearRow?> CurrentYearAsync(string domain, string company, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        return await CurrentYearAsync(conn, null, company, ct);
    }

    private static async Task<PfYearRow?> CurrentYearAsync(SqlConnection conn, SqlTransaction? tx, string company, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("GetCurrentPFYear", conn, tx) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", company);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadYear(r) : null;
    }

    /// <summary>GetSelectedPFYear (the legacy btnNextYear_Click read the year shown in the page label this way, not the greatest year).</summary>
    private static async Task<PfYearRow?> SelectedYearAsync(SqlConnection conn, SqlTransaction? tx, string company, string pfYear, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("GetSelectedPFYear", conn, tx) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@pfYear", pfYear);
        cmd.Parameters.AddWithValue("@companyCode", company);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadYear(r) : null;
    }

    /// <summary>Duplicate guard: the PF_YEAR key is only the Id, so nothing else stops the same year twice (the second rollover would add every balance row again).</summary>
    private static async Task<bool> YearExistsAsync(SqlConnection conn, SqlTransaction? tx, string company, string pfYear, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("SELECT COUNT(1) FROM [PF_YEAR] WHERE [CompanyCode] = @company AND [PFYear] = @year", conn, tx);
        cmd.Parameters.AddWithValue("@company", company);
        cmd.Parameters.AddWithValue("@year", pfYear);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>The PF year text of a start / end month pair, as btnPFYear_Click: "2015-2016" when the years differ, else "2015".</summary>
    public static string PfYearText(int startYear, int endYear) => startYear != endYear ? $"{startYear}-{endYear}" : startYear.ToString();

    /// <summary>
    /// "Create PF Year": inserts the year (the legacy concatenated the values into the INSERT; here they are parameters). The legacy checked nothing else: the table's key is only its Id, so the same year can be
    /// inserted twice. Returns the year text.
    /// </summary>
    public async Task<string> CreateYearAsync(string domain, string company, int startMonth, int startYear, int endMonth, int endYear, CancellationToken ct)
    {
        var text = PfYearText(startYear, endYear);
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await InsertYearAsync(conn, null, company, text, startMonth, endMonth, ct);
        return text;
    }

    private static async Task InsertYearAsync(SqlConnection conn, SqlTransaction? tx, string company, string pfYear, int startMonth, int endMonth, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("INSERT INTO [PF_YEAR]([CompanyCode],[PFYear],[StartMonth],[EndMonth]) VALUES (@company, @year, @start, @end)", conn, tx);
        cmd.Parameters.AddWithValue("@company", company);
        cmd.Parameters.AddWithValue("@year", pfYear);
        cmd.Parameters.AddWithValue("@start", startMonth);
        cmd.Parameters.AddWithValue("@end", endMonth);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// btnNextYear_Click: the next year's text and the two absolute months (year * 100 + month) the contributions and the interest are summed over. A text with a dash ("2025-2026") gives "2026-2027" and
    /// 202507 .. 202606 (first year with the start month, second year with the end month); a single year ("2023") gives "2024" and 202301 .. 202312. A text that is not made of numbers throws FormatException,
    /// like the legacy Convert.ToInt32.
    /// </summary>
    public static (string NextYear, int StartMonth, int EndMonth) NextYearOf(PfYearRow current)
    {
        if (current.PfYear.Contains('-'))
        {
            var parts = current.PfYear.Split('-');
            var year1 = parts[0];
            var year2 = parts[1];
            var next2 = (Convert.ToInt32(year2) + 1).ToString();
            return (year2 + "-" + next2, Convert.ToInt32(year1) * 100 + current.StartMonth, Convert.ToInt32(year2) * 100 + current.EndMonth);
        }
        return ((Convert.ToInt32(current.PfYear) + 1).ToString(), Convert.ToInt32(current.PfYear) * 100 + current.StartMonth, Convert.ToInt32(current.PfYear) * 100 + current.EndMonth);
    }

    /// <summary>The new year's balance: the old balance plus the year's contributions and interest (a new row from the amounts alone when the employee had no balance).</summary>
    public static PfBalanceAmounts NextBalance(PfBalanceAmounts? old, decimal companyContribution, decimal employeeContribution, decimal companyInterest, decimal employeeInterest) =>
        new((old?.CompanyPrincipal ?? 0) + companyContribution, (old?.EmployeePrincipal ?? 0) + employeeContribution, (old?.CompanyProfit ?? 0) + companyInterest, (old?.EmployeeProfit ?? 0) + employeeInterest);

    /// <summary>The employees the routine works on: the legacy took the first 1000 of the company ordered by name (User_SelectEmployeeListALL) and skipped Resigned and Terminated.</summary>
    private static async Task<List<(string Code, string Status)>?> EmployeesAsync(SqlConnection conn, SqlTransaction tx, string company, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("User_SelectEmployeeListALL", conn, tx) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", "");
        cmd.Parameters.AddWithValue("@SortExpression", "ename asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 1000);
        cmd.Parameters.AddWithValue("@CompanyCode", company);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(string, string)>();
        while (await r.ReadAsync(ct))
            list.Add((r.IsDBNull(r.GetOrdinal("code")) ? "" : r.GetString(r.GetOrdinal("code")), r.IsDBNull(r.GetOrdinal("job_status")) ? "" : r.GetString(r.GetOrdinal("job_status"))));
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// GetEmployeeContr: the sum of the PF deduction (ded_PF; ded_PF + ded_1 for company JOYJO) of the months, HALVED and rounded down. Any error gives 0 (the legacy caught it and went on). Both the employee
    /// and the company side of an ordinary company get this number.
    /// </summary>
    private static async Task<decimal> ContributionAsync(SqlConnection conn, SqlTransaction tx, string company, string employee, int start, int end, CancellationToken ct)
    {
        try
        {
            var column = string.Equals("JOYJO", company, StringComparison.OrdinalIgnoreCase) ? "ded_PF+ded_1" : "ded_PF";
            await using var cmd = new SqlCommand($"select isnull(SUM({column}),0) as total from PR_EMP_SAL_LOG_SUM where company_code=@company and emp_code=@emp and abs_mon_SL between @start and @end", conn, tx);
            cmd.Parameters.AddWithValue("@company", company);
            cmd.Parameters.AddWithValue("@emp", employee);
            cmd.Parameters.AddWithValue("@start", start);
            cmd.Parameters.AddWithValue("@end", end);
            var total = Convert.ToDecimal(await cmd.ExecuteScalarAsync(ct));
            return Math.Floor(total / 2);
        }
        catch (Exception) { return 0; }
    }

    /// <summary>
    /// GetEmployeeHSBCPFContr (domain BCSHRS3 only): the rows of SP GetEmployerPFContributions read with the columns ded_amt_employer / ded_amt_employee (LEGACY: the first is stored as the EMPLOYEE amount, the
    /// second as the EMPLOYER amount - the names are crossed). The local database has the ordinary version of that SP (column ded_amt), so this branch cannot run against it: it throws like the legacy would.
    /// </summary>
    private static async Task<(decimal Employee, decimal Employer)> HsbcContributionAsync(SqlConnection conn, SqlTransaction tx, string company, string employee, int start, int end, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("GetEmployerPFContributions", conn, tx) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", company);
        cmd.Parameters.AddWithValue("@empCode", employee);
        cmd.Parameters.AddWithValue("@startMonth", start);
        cmd.Parameters.AddWithValue("@endMonth", end);
        decimal emp = 0, firm = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) { emp += r.GetDecimal(r.GetOrdinal("ded_amt_employer")); firm += r.GetDecimal(r.GetOrdinal("ded_amt_employee")); }
        return (emp, firm);
    }

    private static async Task<decimal> InterestAsync(SqlConnection conn, SqlTransaction tx, string procedure, string company, string employee, int start, int end, CancellationToken ct)
    {
        await using var cmd = new SqlCommand(procedure, conn, tx) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", company);
        cmd.Parameters.AddWithValue("@empCode", employee);
        cmd.Parameters.AddWithValue("@startMonth", start);
        cmd.Parameters.AddWithValue("@endMonth", end);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? r.GetDecimal(0) : 0;
    }

    /// <summary>GetPFBalance = SP GetEmployeePFBalance: the employee's balance of a PF year (it joins TT_EMP, so an employee that is not in TT_EMP has none), or null.</summary>
    private static async Task<PfBalanceAmounts?> BalanceAsync(SqlConnection conn, SqlTransaction tx, string pfYear, string company, string employee, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("GetEmployeePFBalance", conn, tx) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@pfYear", pfYear);
        cmd.Parameters.AddWithValue("@companyCode", company);
        cmd.Parameters.AddWithValue("@empCode", employee);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        decimal D(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? 0 : r.GetDecimal(o); }
        return new PfBalanceAmounts(D("CompanyPrincipal"), D("EmployeePrincipal"), D("CompanyProfit"), D("EmployeeProfit"));
    }

    /// <summary>The legacy alert text of a failure: quotes and line breaks removed, then ":" and the number of employees looked at.</summary>
    public static string FailureText(string message, int employeesSeen) => Regex.Replace(message.Replace("'", ""), @"\r\n?|\n", "") + ":" + employeesSeen;

    /// <summary>
    /// "Create Next Year", all in ONE transaction (the legacy used a TransactionScope over many connections): the new PF year (same start and end month), then for every employee that is not Resigned or
    /// Terminated a new PF_BALANCE row = the old balance + the year's contributions + the year's interest. The first error rolls everything back; the answer is then <see cref="FailureText"/>.
    /// Nothing stops the routine from running twice for the same year (the keys are only Ids): the second run adds the rows again.
    /// </summary>
    public async Task<(bool Ok, string Message)> CreateNextYearAsync(string domain, string company, CancellationToken ct, string? currentYear = null)
    {
        var seen = 0;
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            // currentYear: the year the page shows (legacy lblCurrentYear); without it, the greatest year
            var current = (currentYear is null ? await CurrentYearAsync(conn, tx, company, ct) : await SelectedYearAsync(conn, tx, company, currentYear, ct))
                ?? throw new InvalidOperationException("Object reference not set to an instance of an object.");
            var (nextYear, start, end) = NextYearOf(current);
            if (await YearExistsAsync(conn, tx, company, nextYear, ct)) return (false, $"PF Year {nextYear} already exists. Nothing was created.");
            var employees = await EmployeesAsync(conn, tx, company, ct) ?? throw new InvalidOperationException("Object reference not set to an instance of an object.");
            await InsertYearAsync(conn, tx, company, nextYear, current.StartMonth, current.EndMonth, ct);

            foreach (var (code, status) in employees)
            {
                seen++;
                if (status == "Resigned" || status == "Terminated") continue;
                decimal companyContribution, employeeContribution;
                if (domain == "BCSHRS3") (employeeContribution, companyContribution) = await HsbcContributionAsync(conn, tx, company, code, start, end, ct);
                else { companyContribution = await ContributionAsync(conn, tx, company, code, start, end, ct); employeeContribution = companyContribution; }

                var companyInterest = await InterestAsync(conn, tx, "GetInterestForCompany", company, code, start, end, ct);
                var employeeInterest = await InterestAsync(conn, tx, "GetInterestForEmployee", company, code, start, end, ct);
                var old = await BalanceAsync(conn, tx, current.PfYear, company, code, ct);
                var next = NextBalance(old, companyContribution, employeeContribution, companyInterest, employeeInterest);

                await using var insert = new SqlCommand("INSERT INTO [PF_BALANCE] ([CompanyCode], [PFYear], [EmployeeCode],[CompanyPrincipal], [EmployeePrincipal],[CompanyProfit] ,[EmployeeProfit]) VALUES (@company, @year, @emp, @cp, @ep, @cf, @ef)", conn, tx);
                insert.Parameters.AddWithValue("@company", company);
                insert.Parameters.AddWithValue("@year", nextYear);
                insert.Parameters.AddWithValue("@emp", code);
                insert.Parameters.AddWithValue("@cp", next.CompanyPrincipal);
                insert.Parameters.AddWithValue("@ep", next.EmployeePrincipal);
                insert.Parameters.AddWithValue("@cf", next.CompanyProfit);
                insert.Parameters.AddWithValue("@ef", next.EmployeeProfit);
                await insert.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);
            return (true, "Next Year is created");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch (InvalidOperationException) { /* already rolled back */ }
            return (false, FailureText(ex.Message, seen));
        }
    }
}
