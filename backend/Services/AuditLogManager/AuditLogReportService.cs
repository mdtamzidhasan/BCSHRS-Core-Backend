using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.AuditLogManager;

/// <summary>A row of sp_GetAuditLogsB / sp_GetAuditLogsArchive (legacy AuditLogDB.FillDataRecord: the first row of every result set).</summary>
public record AuditLogRow(string EmpCode, string EmpName, string ColumnName, string OriginalValue, string NewValue);

public record AuditChangeCell(string Original, string New);
public record AuditChangeRow(int Sn, string Code, string Name, IReadOnlyList<AuditChangeCell?> Cells);
public record AuditTab(string Name, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// status: "ok" | "noRecord" | "awaitingApproval" (the month is the company's current month). approved = the rows come from the archive table (already approved).
/// M: changeColumns + changeRows; A: tabs.
/// </summary>
public record AuditLogReport(string Status, bool Approved, string? Message, IReadOnlyList<string>? ChangeColumns, IReadOnlyList<AuditChangeRow>? ChangeRows, IReadOnlyList<AuditTab>? Tabs);

public record AuditComment(string IncomeYear, int Month, string MonthName, string Comment, DateTime CommentsTime, string CompanyCode, string ReportType, string UserName, bool Status);

/// <summary>JavaScriptSerializer wrote dates as "\/Date(ms)\/" (read back as UTC); the new employee save of this API writes ISO text. Both are read.</summary>
public sealed class LegacyDateConverter : JsonConverter<DateTime>
{
    private static readonly Regex Ms = new(@"^/Date\((-?\d+)([+-]\d{4})?\)/$", RegexOptions.Compiled);
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var s = reader.GetString() ?? "";
        var m = Ms.Match(s);
        if (m.Success) return DateTime.UnixEpoch.AddMilliseconds(long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        return DateTime.Parse(s, CultureInfo.InvariantCulture);
    }
    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

public sealed class LegacyNullableDateConverter : JsonConverter<DateTime?>
{
    private static readonly LegacyDateConverter Inner = new();
    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? null : Inner.Read(ref reader, typeof(DateTime), options);
    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options) { if (value is null) writer.WriteNullValue(); else writer.WriteStringValue(value.Value); }
}

/// <summary>
/// Step 5.6: Member/AuditLogReport.aspx ("Change Report", menu ChangeReport 30) and its AuditLogReportingController / AuditLogManager methods:
/// the audit rows of one month — "A" new employees, "M" changed employees — with approve (copy to AuditLogsArchive) and a comments list.
/// The legacy built an HTML string on the server; here the same cells are returned as data.
/// </summary>
public class AuditLogReportService
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new LegacyDateConverter(), new LegacyNullableDateConverter() },
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly IConfiguration _config;
    public AuditLogReportService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>IncomeYearDB.GetList(UserCompanyInfo): SP user_MonthGetList -> mon_name (the drop-down value is the month NAME).</summary>
    public async Task<List<string>> MonthsAsync(string domain, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_MonthGetList", conn) { CommandType = CommandType.StoredProcedure };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(r.GetOrdinal("mon_name")));
        return list;
    }

    /// <summary>
    /// AuditLogManager.GetDateFromIncomeYearAndMonth: month name (exact, case-sensitive) + income year "2015-2016" + the company's income-year start month ->
    /// first / last day. Throws ArgumentException for a month name or income year the legacy would have crashed on.
    /// </summary>
    public static (DateTime Start, DateTime End) Period(string incomeYear, string month, int incomeYearStartMonth)
    {
        var monthValue = Array.IndexOf(Us.DateTimeFormat.MonthNames, month) + 1;
        var parts = (incomeYear ?? "").Split('-');
        if (monthValue < 1 || monthValue > 12 || parts.Length < 2 || !int.TryParse(parts[0], out var y1) || !int.TryParse(parts[1], out var y2))
            throw new ArgumentException("Invalid income year or month.");
        var year = monthValue >= incomeYearStartMonth ? y1 : y2;
        if (year < 1 || year > 9999) throw new ArgumentException("Invalid income year or month.");
        return (new DateTime(year, monthValue, 1), new DateTime(year, monthValue, DateTime.DaysInMonth(year, monthValue)));
    }

    /// <summary>AuditLogDB.GetAuditLog / GetAuditLogArchive: the SP runs a cursor and returns one result set per (employee, column); the first row of each non-empty set is kept.</summary>
    private async Task<List<AuditLogRow>> RowsAsync(string domain, string sp, string companyCode, string eventType, DateTime start, DateTime end, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sp, conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@startDate", start);
        cmd.Parameters.AddWithValue("@endDate", end);
        cmd.Parameters.AddWithValue("@EventType", eventType);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AuditLogRow>();
        do
        {
            if (!await r.ReadAsync(ct)) continue;
            string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : Convert.ToString(r.GetValue(o), CultureInfo.InvariantCulture) ?? ""; }
            list.Add(new AuditLogRow(S("EmpCode"), S("ename"), S("ColumnName"), S("OriginalValue"), S("NewValue")));
        } while (await r.NextResultAsync(ct));
        return list;
    }

    /// <summary>AuditLogManager.GetAuditLog. The archive is read first: rows there mean the month was approved; otherwise the live AuditLogs table is used.</summary>
    public async Task<AuditLogReport> BuildAsync(string domain, string companyCode, int incomeYearStartMonth, int currentMonth, string eventType, string incomeYear, string month, CancellationToken ct)
    {
        var (start, end) = Period(incomeYear, month, incomeYearStartMonth);
        if (start.Year * 100 + start.Month == currentMonth)
            return new AuditLogReport("awaitingApproval", false, month + "," + start.Year + " Change Report  is awaiting for final approval. ", null, null, null);

        var list = await RowsAsync(domain, "sp_GetAuditLogsArchive", companyCode, eventType, start, end, ct);
        var approved = list.Count > 0;
        if (!approved) list = await RowsAsync(domain, "sp_GetAuditLogsB", companyCode, eventType, start, end, ct);
        if (list.Count == 0) return new AuditLogReport("noRecord", approved, "No record Found", null, null, null);
        return eventType == "M" ? Modified(list, approved) : Added(list, approved);
    }

    /// <summary>The "M" table: one row per employee (first appearance), one column per distinct column name; a cell shows the new value, the old value is its detail.</summary>
    public static AuditLogReport Modified(List<AuditLogRow> list, bool approved)
    {
        var columns = list.Select(x => x.ColumnName).Distinct().ToList();
        var rows = new List<AuditChangeRow>();
        var sn = 1;
        foreach (var code in list.Select(x => x.EmpCode).Distinct())
        {
            var own = list.Where(x => x.EmpCode == code).ToList();
            var cells = columns.Select(c => own.FirstOrDefault(x => x.ColumnName.Equals(c)) is { } a ? new AuditChangeCell(a.OriginalValue, a.NewValue) : null).ToList();
            rows.Add(new AuditChangeRow(sn++, code, own[0].EmpName, cells));
        }
        return new AuditLogReport("ok", approved, null, columns.Select(c => c.Replace("Employee", "")).ToList(), rows, null);
    }

    private static string D(DateTime? v) => v is null ? "" : v.Value.ToString(Us);          // legacy "{0}" of a DateTime?: the culture's general date + time
    private static string Day(DateTime v) => v.ToString("MMM-dd, yyyy", Us);
    private static string Yn(bool v) => v ? "YES" : "NO";

    /// <summary>The "A" tabs: every row's NewValue is the JSON of the whole new employee; four tables (Fundaments, JOB SPECIFICATION, Bank Advice, miscellaneous).</summary>
    public static AuditLogReport Added(List<AuditLogRow> list, bool approved)
    {
        string[] fundamentalCols = ["Select all", "SN", "Code", "Name", "Gender", "DOB", "MaritalStatus", "FatherName", "MotherName", "SpouseName", "Spopuse Occupation", "Present Address", "Permanent Address", "NomineeName", "NomineeRelation", "Religion", "Nationality", "Salary Circle", "Tax Zone", "TIN", "Status", "Residential Status", "Employeer Name"];
        string[] jobCols = ["SN", "Code", "Name", "PlaceType", "JobPlacement", "Designation", "CostCenter", "Category", "Grade Category", "Grade", "Step", "Join Date", "Confirm Date", "PF Member Date", "Salary BreakDown", "Job Status", "Currency", "Salary Process", "Finally Settle", "Separation Date", "ClearanceTaken"];
        string[] bankCols = ["SN", "Code", "Name", "Payment to Bank ", "Bank Name 1", "Branch Name 1", "Account No 1", "Comapy Branch 1", "Company Account No 1", "Percent Of Total 1", "Bank Name 2", "Branch Name 2", "Account No 2", "Comapy Branch 2", "Company Account No 2", "Percent Of Total 2", "Bank Name 3", "Branch Name 3", "Account No 3", "Comapy Branch 3", "Company Account No 3", "Percent Of Total 3"];
        string[] miscCols = ["SN", "Code", "Name", "Tel. Office", "Tel. Residential", "Email Address", "Web Address", "Insurence No", "Plan Class", "Place Of Birth", "Height", "Weight", "Blood Group", "Passport No", "National Id", "Heiest Degree", "No of Children", "Remarks"];
        var fundamental = new List<IReadOnlyList<string>>(); var job = new List<IReadOnlyList<string>>(); var bank = new List<IReadOnlyList<string>>(); var misc = new List<IReadOnlyList<string>>();
        var inv = CultureInfo.InvariantCulture;
        var sn = 1;
        foreach (var item in list)
        {
            var e = JsonSerializer.Deserialize<EmployeeBasicInfoModel>(item.NewValue, Json) ?? throw new InvalidOperationException("The audit row has no employee data.");
            var n = sn.ToString(inv);
            fundamental.Add(["", n, e.EmployeeCode ?? "", e.EmployeeName ?? "", e.EmployeeGender ?? "", Day(e.EmployeeDOB), e.EmployeeMaritalStatus ?? "", e.EmployeeFatherName ?? "", e.EmployeeMotherName ?? "", e.EmployeeSpouseName ?? "",
                e.EmployeeSpouseOcupation ?? "", e.EmployeePresentAddress ?? "", e.EmployeePermanentAddress ?? "", e.EmployeeNomineeName ?? "", e.EmployeeNomineeRelation ?? "", e.EmployeeRelegion ?? "", e.EmployeeNationality ?? "",
                e.EmployeeSalarayCircle ?? "", e.EmployeeTaxZone ?? "", e.EmployeeTin ?? "", e.EmployeeStatus ?? "", e.EmployeeResidentialStatus ?? "", e.EmployeeEmployer ?? ""]);
            job.Add([n, e.EmployeeCode ?? "", e.EmployeeName ?? "", e.EmployeePlaceType ?? "", e.EmployeeJobPlacement ?? "", e.EmployeeDesignation ?? "", $"{e.EmployeeCostCenterCode}-{e.EmployeeCostCenterName}", e.EmployeeCategory ?? "",
                e.EmployeeGradeCategory ?? "", e.EmployeeGrade ?? "", e.EmployeeGradeStep ?? "", Day(e.EmployeeJoinDate), D(e.EmployeeConfirmationDate), D(e.EmployeePFMembershipDate), Yn(e.SalaryBreakdown), e.EmployeeJobStatus ?? "",
                e.EmployeeCurrency ?? "", e.EmployeeContinueSalaryProcess ?? "", e.EmployeeFinallySettled ?? "", D(e.EmployeeSeparationDate), Yn(e.ClearanceTaken)]);
            bank.Add([n, e.EmployeeCode ?? "", e.EmployeeName ?? "", e.PaymentThroughBank ? "True" : "False", e.EmployeeBank ?? "", e.EmployeeBranch ?? "", e.EmployeeBankAccount ?? "", e.EmployeeCompanyBranch ?? "", e.EmployeeCompanyAccount ?? "",
                e.EmployeePercentOfTotal.ToString(inv), e.EmployeeBank2 ?? "", e.EmployeeBranch2 ?? "", e.EmployeeBankAccount2 ?? "", e.EmployeeCompanyBranch2 ?? "", e.EmployeeCompanyAccount2 ?? "", e.EmployeePercentOfTotal2.ToString(inv),
                e.EmployeeBank3 ?? "", e.EmployeeBranch3 ?? "", e.EmployeeBankAccount3 ?? "", e.EmployeeCompanyBranch3 ?? "", e.EmployeeCompanyAccount3 ?? "", e.EmployeePercentOfTotal3.ToString(inv)]);
            misc.Add([n, e.EmployeeCode ?? "", e.EmployeeName ?? "", e.EmployeeTelOffice ?? "", e.EmployeeTelResident ?? "", e.EmployeeEmail ?? "", e.EmployeeWebAddress ?? "", e.EmployeeInsurence ?? "", e.EmployeePlanClass ?? "",
                e.EmployeePlaceOfBirth ?? "", e.EmployeeHeight ?? "", e.EmployeeWeight ?? "", e.EmployeeBloodGroup ?? "", e.EmployeePassportNo ?? "", e.EmployeeNationalId ?? "", e.EmployeeHighestDegree ?? "", e.EmployeeChildren.ToString(inv), e.EmployeeRemarks ?? ""]);
            sn++;
        }
        return new AuditLogReport("ok", approved, null, null, null,
        [
            new AuditTab("Fundaments", fundamentalCols, fundamental), new AuditTab("JOB SPECIFICATION", jobCols, job), new AuditTab("Bank Advice", bankCols, bank), new AuditTab("miscellaneous", miscCols, misc),
        ]);
    }

    /// <summary>AuditLogManager.ArchiveAuditLog -> SP sp_InsertAuditLogsArchive (copies the month's AuditLogs rows of the event type to the archive; no duplicate / current-month check). True when rows were copied.</summary>
    public async Task<bool> ApproveAsync(string domain, string companyCode, int incomeYearStartMonth, string eventType, string incomeYear, string month, CancellationToken ct)
    {
        var (start, end) = Period(incomeYear, month, incomeYearStartMonth);
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_InsertAuditLogsArchive", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@startDate", start);
        cmd.Parameters.AddWithValue("@endDate", end);
        cmd.Parameters.AddWithValue("@EventType", eventType);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>AuditLogManager.AddComments -> SP sp_InsertAuditLogsComments (time = now, month = the month number of the period start).</summary>
    public async Task<bool> AddCommentAsync(string domain, string companyCode, int incomeYearStartMonth, string incomeYear, string month, string? comment, string eventType, string userName, CancellationToken ct)
    {
        var (start, _) = Period(incomeYear, month, incomeYearStartMonth);
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_InsertAuditLogsComments", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@Comments", (object?)comment ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@UserName", userName);
        cmd.Parameters.AddWithValue("@DateTime", DateTime.Now);
        cmd.Parameters.AddWithValue("@IncomeYear", incomeYear);
        cmd.Parameters.AddWithValue("@Month", start.Month);
        cmd.Parameters.AddWithValue("@ReportType", eventType);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <summary>AuditLogManager.GetComments -> SP sp_GetAuditLogsComments; status = the comment is the current user's own.</summary>
    public async Task<List<AuditComment>> CommentsAsync(string domain, string companyCode, int incomeYearStartMonth, string incomeYear, string month, string eventType, string currentUser, CancellationToken ct)
    {
        var (start, _) = Period(incomeYear, month, incomeYearStartMonth);
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetAuditLogsComments", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@IncomeYear", incomeYear);
        cmd.Parameters.AddWithValue("@Month", start.Month);
        cmd.Parameters.AddWithValue("@ReportType", eventType);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<AuditComment>();
        while (await r.ReadAsync(ct))
        {
            string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetValue(o).ToString() ?? ""; }
            var m = Convert.ToInt32(r["Month"]);
            var user = S("UserName");
            list.Add(new AuditComment(S("IncomeYear"), m, CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m), S("Comments"), Convert.ToDateTime(r["DateTime"]), S("CompanyCode"), S("ReportType")[..1], user, currentUser.Equals(user)));
        }
        return list;
    }
}
