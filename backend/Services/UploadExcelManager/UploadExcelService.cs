using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExcelDataReader;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;

namespace BCSHRS.Services.UploadExcelManager;

/// <summary>The type of a property of the legacy EmployeeBasicInfo, which decides how the bulk update writes the value (UploadExcelManager.GetDataByDataTypeForSql).</summary>
public enum FieldKind { Str, Date, NullableDate, Int, Dec, Bool, Other }

/// <summary>A property of EmployeeBasicInfo with its TT_EMP column (EmployeeBasicInfoDBFieldName; null / "" = the legacy has no column for it).</summary>
public sealed record BasicField(string Name, string? Column, FieldKind Kind);

/// <summary>One line of the "read" grid (the legacy UploadExcel object): what the sheet says about one employee.</summary>
public class UploadRow
{
    public int Id { get; set; }
    public string EmployeeCode { get; set; } = "";
    public string EmployeeName { get; set; } = "";
    public string EmployeeDesignation { get; set; } = "";
    public string FieldValue { get; set; } = "";
    public string FieldName { get; set; } = "";
    public string DbFieldName { get; set; } = "";
    public bool Status { get; set; }
    public string InfoType { get; set; } = "";
    public string? ProcessedMonth { get; set; }
    public string? IncomeYear { get; set; }
}

/// <summary>The "Read Data" request (UploadExcel): the worksheet, what the sheet holds and where (1-based Excel columns).</summary>
public record UploadReadRequest(string UploadId, string WorkSheetName, string InfoType, string? FieldName, int EmployeeCodeCol, int ValueCol, string? IncomeYear, string? ProcessedMonth);

public class UploadExcelException(string message) : Exception(message);

/// <summary>What the legacy kept in Session["ExcelData"], ["lstEmp"]: the workbook as text cells and the last read, per admin.</summary>
public sealed class UploadedWorkbook
{
    public required string Owner { get; init; }
    public required List<(string Name, string[][] Rows)> Sheets { get; init; }
    public List<UploadRow>? Rows { get; set; }
    public List<EmployeeBasicInfoModel>? NewEmployees { get; set; }
}

/// <summary>The server-side holder of the uploaded workbooks (the legacy used the session): 30 minutes after the last use.</summary>
public class UploadStore(IMemoryCache cache)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    public string Add(UploadedWorkbook book)
    {
        var id = Guid.NewGuid().ToString("N");
        cache.Set("upload:" + id, book, new MemoryCacheEntryOptions { SlidingExpiration = Lifetime });
        return id;
    }

    /// <summary>The workbook, only for the admin who uploaded it.</summary>
    public UploadedWorkbook Get(string id, string owner) =>
        cache.TryGetValue("upload:" + id, out UploadedWorkbook? book) && book!.Owner == owner
            ? book
            : throw new UploadExcelException("The uploaded file is no longer available. Please upload it again.");
}

/// <summary>
/// Step 6.4: Member/UploadExcelFIle.aspx (menu Upload Excel, 31) with UploadExcelController, UploadExcelManager and UploadExcelDB. Upload an Excel workbook, choose the worksheet and what it holds
/// (Basic Information / Earnings / Deduction / Effective Date: one value per employee; New Employee: a fixed 131-column template), read it into a grid, save it.
/// The legacy kept the workbook and the read rows in Session and let the page post the rows back; here both stay on the server (UploadStore) and the save uses only what the server read.
/// </summary>
public class UploadExcelService
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    public static readonly string[] InfoTypes = ["Basic Information", "Earnings", "Deduction", "New Employee", "Effective Date"];
    public const int MaxFileBytes = 5 * 1024 * 1024;       // the page's ngf-max-size

    static UploadExcelService() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);       // the old .xls format needs the Windows code pages

    private readonly IConfiguration _config;
    private readonly EmployeeBasicInfoService _employees;
    private readonly EmployeeJobService _job;
    private readonly EmployeeSaveService _save;
    private readonly ReportFoundationService _foundation;
    public UploadExcelService(IConfiguration config, EmployeeBasicInfoService employees, EmployeeJobService job, EmployeeSaveService save, ReportFoundationService foundation)
    { _config = config; _employees = employees; _job = job; _save = save; _foundation = foundation; }

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    // ---- the properties of EmployeeBasicInfo (GetBasicInfoList) and their columns ------------------------------------------------------------------
    /// <summary>Every public property of the legacy EmployeeBasicInfo in declaration order, with the column of EmployeeBasicInfoDBFieldName. The list the "Basic Information" drop-down offers.</summary>
    public static readonly BasicField[] BasicFields =
    [
        new("Id", null, FieldKind.Int),
        new("EmployeePictures", null, FieldKind.Other),
        new("EmployeeSignature", null, FieldKind.Other),
        new("EmployeeCompanyCode", "company_code", FieldKind.Str),
        new("EmployeeCode", "code", FieldKind.Str),
        new("EmployeeName", "ename", FieldKind.Str),
        new("EmployeeGender", "gender", FieldKind.Str),
        new("EmployeeDOB", "birth_date", FieldKind.Date),
        new("EmployeeMaritalStatus", "marital_status", FieldKind.Str),
        new("EmployeeFatherName", "father", FieldKind.Str),
        new("EmployeeMotherName", "mother", FieldKind.Str),
        new("EmployeeSpouseName", "spouse", FieldKind.Str),
        new("EmployeeSpouseOcupation", "spouse_occup", FieldKind.Str),
        new("EmployeePresentAddress", "addr", FieldKind.Str),
        new("EmployeePermanentAddress", "addr_perm", FieldKind.Str),
        new("EmployeeNomineeName", "nominee_name", FieldKind.Str),
        new("EmployeeNomineeRelation", "nominee_relation", FieldKind.Str),
        new("EmployeeRelegion", "religion", FieldKind.Str),
        new("EmployeeNationality", "nationality", FieldKind.Str),
        new("IsBangladeshi", "bangladeshi", FieldKind.Str),
        new("AllowWebAccess", "web_access", FieldKind.Bool),
        new("EmployeeWebPassword", "pwd", FieldKind.Str),
        new("ResetBrowsingStatus", "", FieldKind.Bool),
        new("EmployeeDepartmentId", null, FieldKind.Int),
        new("EmployeeDesignationId", null, FieldKind.Int),
        new("EmployeeCostCenterId", null, FieldKind.Int),
        new("EmployeeJobLocationId", null, FieldKind.Int),
        new("EmployeeLocation", null, FieldKind.Str),
        new("EmployeePlaceType", "ws_type", FieldKind.Str),
        new("EmployeePlaceTypeCode", "ws_code", FieldKind.Str),
        new("EmployeeJobPlacement", "", FieldKind.Str),
        new("EmployeeDepartment", "dept", FieldKind.Str),
        new("EmployeeDesignation", "desig", FieldKind.Str),
        new("EmployeeJobCode", "job_code", FieldKind.Str),
        new("EmployeeCostCenterCode", "costcenter_code", FieldKind.Str),
        new("EmployeeCostCenterName", "costcenter", FieldKind.Str),
        new("EmployeeJobLocation", "location", FieldKind.Str),
        new("EmployeeCategory", "emp_cat", FieldKind.Str),
        new("EmployeeGradeCategory", "grade_cat", FieldKind.Str),
        new("EmployeeGrade", "grade", FieldKind.Str),
        new("EmployeeGradeStep", "grade_step", FieldKind.Str),
        new("EmployeeJoinDate", "join_date", FieldKind.Date),
        new("EmployeeConfirmationDate", "confirm_date", FieldKind.NullableDate),
        new("EmployeePFMembershipDate", "PF_date", FieldKind.NullableDate),
        new("SalaryBreakdown", "sal_brkdn_compliant", FieldKind.Bool),
        new("EmployeeJobStatus", "job_status", FieldKind.Str),
        new("EmployeeCurrency", "currency", FieldKind.Str),
        new("EmployeeOfficeHour", "", FieldKind.Str),
        new("EmployeeContinueSalaryProcess", "process_salary", FieldKind.Str),
        new("EmployeeFinallySettled", "finally_settled", FieldKind.Str),
        new("EmployeeSeparationDate", "separation_date", FieldKind.NullableDate),
        new("ClearanceTaken", "clearance_taken", FieldKind.Bool),
        new("EmployeeSalarayCircle", "circle", FieldKind.Str),
        new("EmployeeTaxZone", "zone_city", FieldKind.Str),
        new("EmployeeTin", "TIN", FieldKind.Str),
        new("EmployeeStatus", "status", FieldKind.Str),
        new("EmployeeResidentialStatus", "res_status", FieldKind.Str),
        new("EmployeeEmployer", "employer", FieldKind.Str),
        new("PaymentThroughBank", "cheque_pay", FieldKind.Bool),
        new("EmployeeBank", "bank_name", FieldKind.Str),
        new("EmployeeBranch", "bank_branch", FieldKind.Str),
        new("EmployeeCompanyBranch", "company_br", FieldKind.Str),
        new("EmployeeBankAccount", "bank_acc", FieldKind.Str),
        new("EmployeeCompanyAccount", "company_acc", FieldKind.Str),
        new("EmployeePercentOfTotal", "pct", FieldKind.Dec),
        new("BankRoutingNo1", "routing_no1", FieldKind.Str),
        new("EmployeeBank2", "bank_name2", FieldKind.Str),
        new("EmployeeBranch2", "bank_branch2", FieldKind.Str),
        new("EmployeeCompanyBranch2", "company_br2", FieldKind.Str),
        new("EmployeeBankAccount2", "bank_acc2", FieldKind.Str),
        new("EmployeeCompanyAccount2", "company_acc2", FieldKind.Str),
        new("EmployeePercentOfTotal2", "pct2", FieldKind.Dec),
        new("BankRoutingNo2", "routing_no2", FieldKind.Str),
        new("EmployeeBank3", "bank_name3", FieldKind.Str),
        new("EmployeeBranch3", "bank_branch3", FieldKind.Str),
        new("EmployeeCompanyBranch3", "company_br3", FieldKind.Str),
        new("EmployeeBankAccount3", "bank_acc3", FieldKind.Str),
        new("EmployeeCompanyAccount3", "company_acc3", FieldKind.Str),
        new("EmployeePercentOfTotal3", "pct3", FieldKind.Dec),
        new("BankRoutingNo3", "routing_no3", FieldKind.Str),
        new("EmployeeMobile", "mobile", FieldKind.Str),
        new("EmployeeTelOffice", "tel_off", FieldKind.Str),
        new("EmployeeTelResident", "tel_res", FieldKind.Str),
        new("EmployeeEmail", "email", FieldKind.Str),
        new("EmployeeWebAddress", "web", FieldKind.Str),
        new("EmployeeInsurence", "insurance_policy", FieldKind.Str),
        new("EmployeePlanClass", "plan_class", FieldKind.Str),
        new("EmployeePlaceOfBirth", "place_birth", FieldKind.Str),
        new("EmployeeHeight", "height", FieldKind.Str),
        new("EmployeeWeight", "weight", FieldKind.Str),
        new("EmployeeBloodGroup", "blood_gr", FieldKind.Str),
        new("EmployeePassportNo", "passport", FieldKind.Str),
        new("EmployeeNationalId", "National_ID", FieldKind.Str),
        new("EmployeeHighestDegree", "highest_degree", FieldKind.Str),
        new("EmployeeChildren", "cnt_children", FieldKind.Int),
        new("EmployeeRemarks", "rmk", FieldKind.Str),
    ];

    /// <summary>DeductionDBFieldName: the fixed captions and the columns; the company captions ded_cap_1 … 15 map to ded_1 … ded_15.</summary>
    private static readonly (string Caption, string Column)[] FixedDeductions =
    [
        ("Tax", "ded_tax"), ("Loan", "ded_loan_gen"), ("LoanPF", "ded_loan_PF"), ("Adv", "ded_adv"), ("PF", "ded_PF"), ("Penalty", "ded_penalty"), ("Absence", "ded_absence"),
        ("Lunch", "ded_lunch"), ("Transport", "ded_transport"), ("Insurance", "ded_insurance"), ("Others", "ded_oths"),
    ];

    private static bool IsDeductionColumn(string column) => column.StartsWith("ded_", StringComparison.Ordinal) && (FixedDeductions.Any(f => f.Column == column) || Enumerable.Range(1, 15).Any(i => column == $"ded_{i}"));

    // ---- the drop-down lists ---------------------------------------------------------------------------------------------------------------------
    /// <summary>GetDeductionList: the ten fixed captions, the company's switched-on captions 1 … 15, then "Others".</summary>
    public static List<string> DeductionList(CompanyInformationModel company)
    {
        var list = new List<string> { "Tax", "Loan", "LoanPF", "Adv", "PF", "Penalty", "Absence", "Lunch", "Transport", "Insurance" };
        for (var i = 1; i <= 15; i++)
            if (company.Options.TryGetValue($"opt_ded_{i}", out var on) && on) list.Add(company.Captions[$"ded_cap_{i}"] ?? "");
        list.Add("Others");
        return list;
    }

    /// <summary>GetEarningList: sp_GetCompanySalaryComponents (company, current income year) → the component names.</summary>
    public async Task<List<(string Name, string Code)>> SalaryComponentsAsync(string domain, CompanyInformationModel company, CancellationToken ct, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var own = conn is null;
        conn ??= Open(domain);
        if (own) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = new SqlCommand("sp_GetCompanySalaryComponents", conn, tx) { CommandType = CommandType.StoredProcedure };
            cmd.Parameters.AddWithValue("@companyCode", company.CompanyCode);
            cmd.Parameters.AddWithValue("@incomeYear", (object?)company.CurrentIncomeYear ?? DBNull.Value);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var list = new List<(string, string)>();
            while (await r.ReadAsync(ct)) list.Add((r.GetString(r.GetOrdinal("comp_name")), r.GetString(r.GetOrdinal("comp_code"))));
            return list;
        }
        finally { if (own) await conn.DisposeAsync(); }
    }

    // ---- upload ----------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// UploadAndProcess: the workbook is read (.xls and .xlsx) into text cells, one table per worksheet; the answer is the list of worksheet names. A number is its text without a decimal point when it is whole,
    /// a date cell is its Excel serial number (the legacy reader showed dates as numbers, and the code turns them back with FromOADate).
    /// </summary>
    public static UploadedWorkbook Parse(string owner, Stream file)
    {
        try
        {
            using var reader = ExcelReaderFactory.CreateReader(file);
            var set = reader.AsDataSet(new ExcelDataSetConfiguration { UseColumnDataType = false, ConfigureDataTable = _ => new ExcelDataTableConfiguration { UseHeaderRow = false } });
            var sheets = new List<(string, string[][])>();
            foreach (DataTable table in set.Tables)
            {
                var rows = new string[table.Rows.Count][];
                for (var i = 0; i < rows.Length; i++)
                {
                    var cells = new string[table.Columns.Count];
                    for (var c = 0; c < cells.Length; c++) cells[c] = CellText(table.Rows[i][c]);
                    rows[i] = cells;
                }
                sheets.Add((table.TableName, rows));
            }
            return new UploadedWorkbook { Owner = owner, Sheets = sheets };
        }
        catch (Exception) { throw new UploadExcelException("The file could not be read as an Excel workbook. Please choose an .xls or .xlsx file."); }      // plain words, not the library text ("Invalid file signature.")
    }

    private static string CellText(object? v) => v switch
    {
        null or DBNull => "",
        string s => s,
        double d => Number(d),
        DateTime dt => Number(dt.ToOADate()),
        bool b => b ? "True" : "False",
        IFormattable f => f.ToString(null, Us),
        _ => v.ToString() ?? "",
    };

    private static string Number(double d) => d == Math.Floor(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString(Us);

    private static string Cell(string[] row, int index) => index >= 0 && index < row.Length ? row[index] : throw new IndexOutOfRangeException($"Cannot find column {index}.");

    private static string[][]? Sheet(UploadedWorkbook book, string name) => book.Sheets.FirstOrDefault(s => s.Name == name).Rows;

    // ---- read: one value per employee ------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// ReadData: the first row of the sheet is the header and is skipped; every row with an employee code becomes a line (Status = the code is an employee of the company; name and designation
    /// from the employee). Value: Retro / "Salary" fields → the date (a serial number turned into a date, full text); a "Basic Information" field of type DateTime → short date; anything else → the cell text.
    /// </summary>
    public async Task<List<UploadRow>> ReadAsync(UploadedWorkbook book, UploadReadRequest req, string domain, CompanyInformationModel company, CancellationToken ct)
    {
        if (req.EmployeeCodeCol < 1 || req.ValueCol < 1) throw new UploadExcelException("The Excel column numbers start at 1.");
        int codeCol = req.EmployeeCodeCol - 1, valueCol = req.ValueCol - 1;                  // the legacy: -1 (the page counts from 1)
        var rows = Sheet(book, req.WorkSheetName);
        var result = new List<UploadRow>();

        if (rows is { Length: > 0 })
        {
            var employees = await _employees.AllEmployeesAsync(domain, company.CompanyCode, ct);
            string dbField = "";
            var kind = FieldKind.Str;
            if (req.InfoType == "Basic Information")
            {
                var field = BasicFields.FirstOrDefault(f => f.Name == req.FieldName) ?? throw new UploadExcelException("Object reference not set to an instance of an object.");   // legacy: GetProperty(...) null
                dbField = field.Column ?? "";
                kind = field.Kind;
            }
            else if (req.InfoType == "Deduction") dbField = DeductionColumn(req.FieldName ?? "", company);
            else if (req.InfoType == "Earnings") dbField = "cash_amt";

            var id = 1;
            for (var index = 1; index < rows.Length; index++)                                  // index 0 is the header
            {
                var row = rows[index];
                var code = Cell(row, codeCol);
                if (code == "") continue;
                var line = new UploadRow { Id = id++, EmployeeCode = code };
                var emp = employees.FirstOrDefault(e => (string?)e["employeeCode"] == code);
                if (emp is not null)
                {
                    line.Status = true;
                    line.EmployeeName = (string?)emp["employeeName"] ?? "";
                    line.EmployeeDesignation = (string?)emp["employeeDesignation"] ?? "";
                }
                line.FieldName = req.FieldName ?? "";
                var cell = Cell(row, valueCol);
                if (req.FieldName is "Retro" or "Salary")
                {
                    line.FieldValue = DateTime.FromOADate(double.Parse(cell, Us)).ToString(Us);                 // legacy: date1.ToString()
                    line.IncomeYear = req.IncomeYear;
                    line.ProcessedMonth = req.ProcessedMonth;
                }
                else line.FieldValue = kind == FieldKind.Date ? DateTime.FromOADate(long.Parse(cell, Us)).ToString("d", Us) : cell;   // ToShortDateString
                line.DbFieldName = dbField;
                line.InfoType = req.InfoType;
                result.Add(line);
            }
        }
        book.Rows = result;
        return result;
    }

    /// <summary>GetDbFieldName(typeof(DeductionDBFieldName), caption): the fixed captions first, then the company's captions 1 … 15 (the first that matches). "" when nothing matches.</summary>
    private static string DeductionColumn(string caption, CompanyInformationModel company)
    {
        var fixedHit = FixedDeductions.FirstOrDefault(f => f.Caption == caption);
        if (fixedHit.Column is not null) return fixedHit.Column;
        for (var i = 1; i <= 15; i++)
            if (company.Captions.TryGetValue($"ded_cap_{i}", out var c) && c is not null && c == caption) return $"ded_{i}";
        return "";
    }

    // ---- read: new employees ---------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// ReadDataNewEmployee: the fixed template. The first row with a code in column B is the header and is skipped; a row whose code is empty is skipped; a row that cannot be converted (a missing
    /// column, a bad date or number) is dropped without a word. The employee is completed the way the employee page does (SetEmployeeObjectValue: ids, job code, the admin's company).
    /// </summary>
    public async Task<List<EmployeeBasicInfoModel>> ReadNewEmployeesAsync(UploadedWorkbook book, string worksheet, string domain, CompanyInformationModel company, CancellationToken ct)
    {
        var list = new List<EmployeeBasicInfoModel>();
        var rows = Sheet(book, worksheet) ?? [];
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        var first = true;
        foreach (var item in rows)
        {
            if (item.Length > 1 && item[1] == "") continue;
            try
            {
                if (first) { first = false; continue; }
                var e = new EmployeeBasicInfoModel();
                string S(int i) => Cell(item, i);
                DateTime Oa(int i) => DateTime.FromOADate(double.Parse(S(i), Us));
                DateTime? OaOrNull(int i) => S(i) != "" ? Oa(i) : null;
                int IntOr0(int i) => S(i) != "" ? int.Parse(S(i), Us) : 0;
                e.EmployeeCompanyCode = S(0); e.EmployeeCode = S(1); e.EmployeeName = S(2); e.EmployeeDesignation = S(3); e.EmployeeJobCode = S(4); e.EmployeeJobLocation = S(6);
                e.EmployeeGender = S(7); e.EmployeeCategory = S(8); e.EmployeeEmployer = S(9); e.EmployeeSpouseName = S(10); e.EmployeeFatherName = S(11); e.EmployeeMotherName = S(12);
                e.EmployeePresentAddress = S(13); e.EmployeePermanentAddress = S(14); e.EmployeeDOB = Oa(15); e.EmployeeJoinDate = Oa(16); e.EmployeeSeparationDate = OaOrNull(17);
                e.ClearanceTaken = S(18) == "YES"; e.EmployeeFinallySettled = S(19); e.EmployeePFMembershipDate = OaOrNull(20); e.EmployeeDepartment = S(21);
                e.EmployeePlaceType = S(24); e.EmployeePlaceTypeCode = S(25); e.EmployeeJobPlacement = S(26); e.EmployeeGrade = S(28); e.EmployeeGradeStep = S(29); e.EmployeeGradeCategory = S(30);
                e.EmployeeSalarayCircle = S(31); e.EmployeeTaxZone = S(32); e.EmployeeStatus = S(33); e.EmployeeResidentialStatus = S(34); e.EmployeeJobStatus = S(35); e.EmployeeTin = S(36);
                e.EmployeeTelOffice = S(39); e.EmployeeTelResident = S(40); e.EmployeeConfirmationDate = OaOrNull(41); e.EmployeeEmail = S(43); e.EmployeeNomineeName = S(45); e.EmployeeNomineeRelation = S(46);
                e.EmployeeInsurence = S(47); e.EmployeePlanClass = S(48); e.EmployeePlaceOfBirth = S(49); e.EmployeeNationality = S(50); e.EmployeeRelegion = S(51); e.EmployeeHeight = S(52);
                e.EmployeeWeight = S(53); e.EmployeeBloodGroup = S(54); e.EmployeePassportNo = S(55); e.EmployeeNationalId = S(56); e.EmployeeHighestDegree = S(57); e.EmployeeMaritalStatus = S(58);
                e.EmployeeChildren = IntOr0(59); e.EmployeeSpouseOcupation = S(60); e.EmployeeRemarks = S(61); e.IsBangladeshi = S(62);
                e.EmployeeBank = S(90); e.EmployeeBranch = S(91); e.EmployeeBankAccount = S(92); e.EmployeePercentOfTotal = IntOr0(93); e.EmployeeCompanyBranch = S(94); e.EmployeeCompanyAccount = S(95);
                e.EmployeeBank2 = S(96); e.EmployeeBranch2 = S(97); e.EmployeeBankAccount2 = S(98); e.EmployeePercentOfTotal2 = IntOr0(99); e.EmployeeCompanyBranch2 = S(100); e.EmployeeCompanyAccount2 = S(101);
                e.EmployeeBank3 = S(102); e.EmployeeBranch3 = S(103); e.EmployeeBankAccount3 = S(104); e.EmployeePercentOfTotal3 = IntOr0(105); e.EmployeeCompanyBranch3 = S(106); e.EmployeeCompanyAccount3 = S(107);
                e.PaymentThroughBank = S(108) == "YES"; e.EmployeeCurrency = S(113); e.EmployeeContinueSalaryProcess = S(116); e.EmployeeCostCenterCode = S(117); e.EmployeeCostCenterName = S(118);
                e.SalaryBreakdown = S(130) == "YES";
                await _save.SetEmployeeObjectValueAsync(conn, e, company.CompanyCode, ct);
                list.Add(e);
            }
            catch (Exception) { /* the legacy dropped the row without a message */ }
        }
        book.NewEmployees = list;
        return list;
    }

    private static string Show(DateTime d) => d.ToString(Us);                                  // "{0}" of a DateTime
    private static string Show(DateTime? d) => d is null ? "" : Show(d.Value);

    /// <summary>GenerateTabEmplist: the four tables Fundaments / JOB SPECIFICATION / Bank Advice / miscellaneous, with the legacy columns and cell formats (the dates that are not "Join Date" are written in full).</summary>
    public static List<AuditTab> Tabs(IReadOnlyList<EmployeeBasicInfoModel> list)
    {
        string[] fundamental = ["SN", "Code", "Name", "Gender", "DOB", "MaritalStatus", "FatherName", "MotherName", "SpouseName", "Spopuse Occupation", "Present Address", "Permanent Address", "NomineeName", "NomineeRelation", "Religion", "Nationality", "Salary Circle", "Tax Zone", "TIN", "Status", "Residential Status", "Employeer Name"];
        string[] job = ["SN", "Code", "Name", "PlaceType", "JobPlacement", "Designation", "Location", "Job Code", "CostCenter", "Category", "Grade Category", "Grade", "Step", "Join Date", "Confirm Date", "PF Member Date", "Salary BreakDown", "Job Status", "Currency", "Salary Process", "Finally Settle", "Separation Date", "ClearanceTaken"];
        string[] bank = ["SN", "Code", "Name", "Payment to Bank ", "Bank Name 1", "Branch Name 1", "Account No 1", "Comapy Branch 1", "Company Account No 1", "Percent Of Total 1", "Bank Name 2", "Branch Name 2", "Account No 2", "Comapy Branch 2", "Company Account No 2", "Percent Of Total 2", "Bank Name 3", "Branch Name 3", "Account No 3", "Comapy Branch 3", "Company Account No 3", "Percent Of Total 3"];
        string[] misc = ["SN", "Code", "Name", "Tel. Office", "Tel. Residential", "Email Address", "Web Address", "Insurence No", "Plan Class", "Place Of Birth", "Height", "Weight", "Blood Group", "Passport No", "National Id", "Heiest Degree", "No of Children", "Remarks"];
        var f = new List<IReadOnlyList<string>>(); var j = new List<IReadOnlyList<string>>(); var b = new List<IReadOnlyList<string>>(); var m = new List<IReadOnlyList<string>>();
        var sn = 1;
        foreach (var e in list)
        {
            var n = sn.ToString(CultureInfo.InvariantCulture);
            string P(decimal v) => v.ToString(CultureInfo.InvariantCulture);
            f.Add([n, e.EmployeeCode ?? "", e.EmployeeName ?? "", e.EmployeeGender ?? "", Show(e.EmployeeDOB), e.EmployeeMaritalStatus ?? "", e.EmployeeFatherName ?? "", e.EmployeeMotherName ?? "", e.EmployeeSpouseName ?? "", e.EmployeeSpouseOcupation ?? "",
                e.EmployeePresentAddress ?? "", e.EmployeePermanentAddress ?? "", e.EmployeeNomineeName ?? "", e.EmployeeNomineeRelation ?? "", e.EmployeeRelegion ?? "", e.EmployeeNationality ?? "", e.EmployeeSalarayCircle ?? "", e.EmployeeTaxZone ?? "",
                e.EmployeeTin ?? "", e.EmployeeStatus ?? "", e.EmployeeResidentialStatus ?? "", e.EmployeeEmployer ?? ""]);
            j.Add([n, e.EmployeeCode ?? "", e.EmployeeName ?? "", e.EmployeePlaceType ?? "", e.EmployeeJobPlacement ?? "", e.EmployeeDesignation ?? "", e.EmployeeJobLocation ?? "", e.EmployeeJobCode ?? "", $"{e.EmployeeCostCenterCode}-{e.EmployeeCostCenterName}",
                e.EmployeeCategory ?? "", e.EmployeeGradeCategory ?? "", e.EmployeeGrade ?? "", e.EmployeeGradeStep ?? "", e.EmployeeJoinDate.ToString("MMM-dd, yyyy", Us), Show(e.EmployeeConfirmationDate), Show(e.EmployeePFMembershipDate), e.SalaryBreakdown ? "YES" : "NO",
                e.EmployeeJobStatus ?? "", e.EmployeeCurrency ?? "", e.EmployeeContinueSalaryProcess ?? "", e.EmployeeFinallySettled ?? "", Show(e.EmployeeSeparationDate), e.ClearanceTaken ? "YES" : "NO"]);
            b.Add([n, e.EmployeeCode ?? "", e.EmployeeName ?? "", e.PaymentThroughBank ? "True" : "False", e.EmployeeBank ?? "", e.EmployeeBranch ?? "", e.EmployeeBankAccount ?? "", e.EmployeeCompanyBranch ?? "", e.EmployeeCompanyAccount ?? "", P(e.EmployeePercentOfTotal),
                e.EmployeeBank2 ?? "", e.EmployeeBranch2 ?? "", e.EmployeeBankAccount2 ?? "", e.EmployeeCompanyBranch2 ?? "", e.EmployeeCompanyAccount2 ?? "", P(e.EmployeePercentOfTotal2),
                e.EmployeeBank3 ?? "", e.EmployeeBranch3 ?? "", e.EmployeeBankAccount3 ?? "", e.EmployeeCompanyBranch3 ?? "", e.EmployeeCompanyAccount3 ?? "", P(e.EmployeePercentOfTotal3)]);
            m.Add([n, e.EmployeeCode ?? "", e.EmployeeName ?? "", e.EmployeeTelOffice ?? "", e.EmployeeTelResident ?? "", e.EmployeeEmail ?? "", e.EmployeeWebAddress ?? "", e.EmployeeInsurence ?? "", e.EmployeePlanClass ?? "", e.EmployeePlaceOfBirth ?? "",
                e.EmployeeHeight ?? "", e.EmployeeWeight ?? "", e.EmployeeBloodGroup ?? "", e.EmployeePassportNo ?? "", e.EmployeeNationalId ?? "", e.EmployeeHighestDegree ?? "", e.EmployeeChildren.ToString(CultureInfo.InvariantCulture), e.EmployeeRemarks ?? ""]);
            sn++;
        }
        return [new AuditTab("Fundaments", fundamental, f), new AuditTab("JOB SPECIFICATION", job, j), new AuditTab("Bank Advice", bank, b), new AuditTab("miscellaneous", misc, m)];
    }

    // ---- save: the one-value-per-employee types ----------------------------------------------------------------------------------------------------
    /// <summary>
    /// SaveData: every line with Status (an employee of the company) is written in one transaction; the audit log gets a row ('M') when the value differs from the stored one. Returns the number of
    /// lines written, or throws the first error (the transaction is rolled back: nothing is saved). The type of the FIRST line decides for all.
    /// </summary>
    public async Task<int> SaveAsync(UploadedWorkbook book, string domain, CompanyInformationModel company, string userName, CancellationToken ct)
    {
        var lines = book.Rows;
        if (lines is null || lines.Count == 0) throw new UploadExcelException("There is no data to save. Read the data first.");
        var infoType = lines[0].InfoType;
        var all = await _employees.AllEmployeesAsync(domain, company.CompanyCode, ct);

        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        var saved = 0;
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            Dictionary<string, object?>? Emp(string code) => all.FirstOrDefault(e => (string?)e["employeeCode"] == code);

            if (infoType == "Basic Information")
            {
                foreach (var item in lines.Where(l => l.Status))
                {
                    var emp = Emp(item.EmployeeCode);
                    if (emp is null) continue;                                                       // legacy: the update only runs for a found employee
                    var oldValue = emp.TryGetValue(char.ToLowerInvariant(item.FieldName[0]) + item.FieldName[1..], out var ov) && ov is not null ? Convert.ToString(ov, Us) ?? "" : "";
                    if (item.FieldValue != oldValue)
                        await EmployeeSaveService.AuditAsync(cmd, userName, item.EmployeeCode, company.CompanyCode, 'M', item.FieldName, oldValue, item.FieldValue, ct);
                    var field = BasicFields.First(f => f.Name == item.FieldName);
                    await UpdateColumnAsync(cmd, item.DbFieldName, field.Kind, item.FieldValue, item.EmployeeCode, (string?)emp["employeeCompanyCode"] ?? "", ct);
                    saved++;
                }
            }
            else if (infoType == "Deduction")
            {
                var jobCompany = await _job.CompanyInfoAsync(domain, company.CompanyCode, ct);
                foreach (var item in lines.Where(l => l.Status))
                {
                    var deduction = await _job.DeductionAsync(domain, jobCompany!, item.EmployeeCode, ct);              // legacy: GetEmployeeDeduction (code LIKE '%code%', the first)
                    var emp = Emp(item.EmployeeCode) ?? throw new NullReferenceException("Object reference not set to an instance of an object.");
                    var oldValue = item.DbFieldName != "" && deduction.TryGetValue(item.DbFieldName, out var ov) && ov is not null ? Convert.ToString(ov, Us) ?? "" : "";
                    var value = Convert.ToDecimal(item.FieldValue, Us);
                    if (!(value.ToString("#.0000", Us) == oldValue || value.ToString("#.00", Us) == oldValue))
                        await EmployeeSaveService.AuditAsync(cmd, userName, item.EmployeeCode, company.CompanyCode, 'M', item.FieldName, oldValue, item.FieldValue, ct);
                    if (item.DbFieldName == "") throw new NullReferenceException("Object reference not set to an instance of an object.");
                    await UpdateColumnAsync(cmd, item.DbFieldName, FieldKind.Dec, item.FieldValue, item.EmployeeCode, (string?)emp["employeeCompanyCode"] ?? "", ct);
                    saved++;
                }
            }
            else if (infoType == "Earnings")
            {
                var components = await SalaryComponentsAsync(domain, company, ct, conn, tx);
                var name = lines[0].FieldName;
                var comCode = components.Where(c => c.Name == name).Select(c => c.Code).SingleOrDefault() ?? "";           // Single: two components of that name = an error, as the legacy
                foreach (var item in lines.Where(l => l.Status))
                {
                    var earnings = await EarningsAsync(conn, tx, company, item.EmployeeCode, ct);
                    if (earnings is null) continue;
                    var ear = earnings.Where(e => e.Code == comCode).Cast<(string Code, decimal Cash)?>().SingleOrDefault();
                    var oldValue = ear is { } e1 ? e1.Cash.ToString("#.0000", Us) : "";
                    var value = Convert.ToDecimal(item.FieldValue, Us);
                    if (value.ToString("#.0000", Us) != oldValue)
                        await EmployeeSaveService.AuditAsync(cmd, userName, item.EmployeeCode, company.CompanyCode, 'M', item.FieldName, oldValue, item.FieldValue, ct, "TT_EMP_SAL");
                    cmd.Parameters.Clear();
                    cmd.CommandText = "sp_UpdateEmployeeEarningSingleItem";
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.AddWithValue("@company_code", company.CompanyCode);
                    cmd.Parameters.AddWithValue("@emp_code", item.EmployeeCode);
                    cmd.Parameters.AddWithValue("@comp_code", comCode);
                    cmd.Parameters.AddWithValue("@cash_amt", value);
                    await cmd.ExecuteNonQueryAsync(ct);
                    cmd.Parameters.Clear();
                    saved++;
                }
            }
            else if (infoType == "Effective Date")
            {
                // the month and the income year of the FIRST line decide for all; July is taken as the start of the income year (the legacy hard-coded it)
                var monthName = lines[0].ProcessedMonth;
                var incomeYear = lines[0].IncomeYear;
                var parts = incomeYear!.Split('-');
                var month = DateTime.ParseExact(monthName!, "MMMM", Us).Month;
                var year = month > 6 ? Convert.ToInt32(parts[0]) : Convert.ToInt32(parts[1]);
                var absMonth = year * 100 + month;
                var otRetro = false;                                                                                     // legacy: declared outside the loop, never reset
                foreach (var item in lines.Where(l => l.Status))
                {
                    var isRetro = item.FieldName == "Retro";
                    if (item.FieldName == "OT") otRetro = true;
                    cmd.Parameters.Clear();
                    cmd.CommandText = "sp_InsertUpdateSalaryChangeLog";
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.AddWithValue("@company_code", company.CompanyCode);
                    cmd.Parameters.AddWithValue("@emp_code", item.EmployeeCode);
                    cmd.Parameters.AddWithValue("@is_retro", isRetro);
                    cmd.Parameters.AddWithValue("@ot_retro", otRetro);
                    cmd.Parameters.AddWithValue("@effective_date", Convert.ToDateTime(item.FieldValue, Us));
                    cmd.Parameters.AddWithValue("@processed_month", absMonth);
                    cmd.Parameters.AddWithValue("@income_yr", incomeYear);
                    cmd.Parameters.AddWithValue("@month", monthName);
                    await cmd.ExecuteNonQueryAsync(ct);
                    cmd.Parameters.Clear();
                    saved++;
                }
            }
            await tx.CommitAsync(ct);
            return saved;
        }
        catch (Exception ex)
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch { /* already rolled back */ }
            throw new UploadExcelException("Error: " + ex.Message);
        }
    }

    /// <summary>sp_GetEmployeeEarning inside the transaction (the legacy read through the same command): (component code, cash amount) per component; null when there is no row.</summary>
    private static async Task<List<(string Code, decimal Cash)>?> EarningsAsync(SqlConnection conn, SqlTransaction tx, CompanyInformationModel company, string empCode, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("sp_GetEmployeeEarning", conn, tx) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", company.CompanyCode);
        cmd.Parameters.AddWithValue("@incomeYear", (object?)company.CurrentIncomeYear ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@empCode", empCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var list = new List<(string, decimal)>();
        while (await r.ReadAsync(ct))
            list.Add((r.IsDBNull(r.GetOrdinal("comp_code")) ? "" : r.GetString(r.GetOrdinal("comp_code")), r.IsDBNull(r.GetOrdinal("cash_amt")) ? 0m : r.GetDecimal(r.GetOrdinal("cash_amt"))));
        return list;
    }

    /// <summary>
    /// UploadExcelDB.UpdateData: UPDATE TT_EMP SET column = value WHERE code AND company_code. The legacy built the statement with the column name and the value from the posted line (SQL injection,
    /// any column); here the column must be one of the known ones (the basic-info column of the field, or a deduction column) and the value is a parameter.
    /// The kinds the legacy could not write (booleans, nullable dates, objects) failed with a SQL syntax error; a number that is not a number with "Invalid column name".
    /// </summary>
    private static async Task UpdateColumnAsync(SqlCommand cmd, string column, FieldKind kind, string value, string code, string companyCode, CancellationToken ct)
    {
        var known = column != "" && (BasicFields.Any(f => f.Column == column) || IsDeductionColumn(column));
        if (!known) throw new InvalidOperationException("Incorrect syntax near '='.");
        object parameter = kind switch
        {
            FieldKind.Str => value,
            FieldKind.Date => DateTime.TryParseExact(value, "M/d/yyyy", Us, DateTimeStyles.None, out var d) ? d : throw new InvalidOperationException("Conversion failed when converting date and/or time from character string."),
            FieldKind.Int or FieldKind.Dec => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : throw new InvalidOperationException($"Invalid column name '{value}'."),
            _ => throw new InvalidOperationException("Incorrect syntax near the keyword 'Where'."),
        };
        cmd.Parameters.Clear();
        cmd.CommandType = CommandType.Text;
        cmd.CommandText = $"UPDATE TT_EMP SET [{column}] = @value WHERE code = @code AND company_code = @companyCode";
        cmd.Parameters.AddWithValue("@value", parameter);
        cmd.Parameters.AddWithValue("@code", code);
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        await cmd.ExecuteNonQueryAsync(ct);
        cmd.Parameters.Clear();
    }

    // ---- save: new employees ---------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// SaveNewEmployee: for every employee read from the template an 'A' audit row (the whole object as JSON) and SP_InsertUpdateEmployeeBasicInfo_TT_EMP, in one transaction. The SP inserts OR
    /// updates by code: an employee that already exists is overwritten (and still audited as 'A'). Returns the number written; an error rolls everything back and is thrown.
    /// </summary>
    public async Task<int> SaveNewEmployeesAsync(UploadedWorkbook book, string domain, string userName, CancellationToken ct)
    {
        var list = book.NewEmployees ?? [];
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            foreach (var item in list)
            {
                await EmployeeSaveService.AuditAsync(cmd, userName, item.EmployeeCode!, item.EmployeeCompanyCode!, 'A', "EmployeeBasicInfo", null, JsonSerializer.Serialize(item), ct);
                cmd.Parameters.Clear();
                cmd.CommandText = "SP_InsertUpdateEmployeeBasicInfo_TT_EMP";
                cmd.CommandType = CommandType.StoredProcedure;
                EmployeeSaveService.AddSaveParameters(cmd, item);
                await cmd.ExecuteNonQueryAsync(ct);
                cmd.Parameters.Clear();
            }
            await tx.CommitAsync(ct);
            return list.Count;
        }
        catch (Exception ex)
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch { /* already rolled back */ }
            throw new UploadExcelException(ex.Message);
        }
    }
}
