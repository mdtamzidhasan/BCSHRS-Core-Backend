using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.EmployeeBasicInfoManager;

/// <summary>
/// The read side of the legacy EmployeeBasicInfoController (Member/EmployeeUI.aspx): the stored procedures of the company database of the admin's
/// domain (BCSHRS1..4), same SPs, same parameters, same column handling (EmployeeDB.cs / EmployeeBasicInfoManager.cs).
/// </summary>
public class EmployeeBasicInfoService
{
    private readonly IConfiguration _config;
    public EmployeeBasicInfoService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>A stored procedure whose first column is a string; null when it returns no row (the legacy returned a null list).</summary>
    private async Task<List<string>?> ListAsync(string domain, string sp, Action<SqlCommand> parameters, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sp, conn) { CommandType = CommandType.StoredProcedure };
        parameters(cmd);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!r.HasRows) return null;
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    public Task<List<string>?> JobSpacesAsync(string domain, string companyCode, string? spaceType, CancellationToken ct) =>
        ListAsync(domain, "sp_GetJobSpaceName", c => { c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@spaceType", (object?)spaceType ?? DBNull.Value); }, ct);

    public Task<List<string>?> DesignationsAsync(string domain, string companyCode, string? spaceType, string? jobSpace, CancellationToken ct) =>
        ListAsync(domain, "sp_GetJobDesignation", c => { c.Parameters.AddWithValue("@companyCode", companyCode); c.Parameters.AddWithValue("@spaceType", (object?)spaceType ?? DBNull.Value); c.Parameters.AddWithValue("@jobSpace", (object?)jobSpace ?? DBNull.Value); }, ct);

    public Task<List<string>?> EmpCategoriesAsync(string domain, CancellationToken ct) => ListAsync(domain, "sp_GetEmpCategories", _ => { }, ct);
    public Task<List<string>?> GradeCategoriesAsync(string domain, CancellationToken ct) => ListAsync(domain, "sp_GetGradeCategories", _ => { }, ct);
    public Task<List<string>?> OfficeHoursAsync(string domain, CancellationToken ct) => ListAsync(domain, "sp_GetOfficeHours", _ => { }, ct);
    public Task<List<string>?> SalaryCirclesAsync(string domain, CancellationToken ct) => ListAsync(domain, "sp_GetSalarayCircles", _ => { }, ct);
    public Task<List<string>?> TaxZonesAsync(string domain, CancellationToken ct) => ListAsync(domain, "sp_GetTaxZones", _ => { }, ct);

    /// <summary>EmployeeDB.GetLocation: ExecuteScalar, "..." when there is no row.</summary>
    public async Task<string> LocationAsync(string domain, string companyCode, string? designation, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetLocation", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@designation", (object?)designation ?? DBNull.Value);
        var obj = await cmd.ExecuteScalarAsync(ct);
        return obj != null ? obj.ToString()! : "...";
    }

    /// <summary>EmployeeDB.GetCostCenter: "code - name" of the first row, empty when there is none.</summary>
    public async Task<string> CostCenterAsync(string domain, string companyCode, string? designation, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetCostCenter", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@designation", (object?)designation ?? DBNull.Value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? $"{r.GetString(0)} - {r.GetString(1)}" : string.Empty;
    }

    // ---- EmployeeDB.FillDataRecordEmployeeBasicDetails: (json name, column, how the legacy read it) ----------------------------------------------
    internal enum K { Str, StrRaw, Date, DateNull, Num, YesNo, DecNull, Count }
    internal static readonly (string Name, string Column, K Kind)[] Map =
    [
        ("employeeCompanyCode", "company_code", K.Str), ("employeeCode", "code", K.Str), ("employeeName", "ename", K.Str), ("employeeGender", "gender", K.Str),
        ("employeeDOB", "birth_date", K.Date), ("employeeMaritalStatus", "marital_status", K.Str), ("employeeFatherName", "father", K.Str), ("employeeMotherName", "mother", K.Str),
        ("employeeSpouseName", "spouse", K.Str), ("employeeSpouseOcupation", "spouse_occup", K.Str), ("employeePresentAddress", "addr", K.Str), ("employeePermanentAddress", "addr_perm", K.Str),
        ("employeeNomineeName", "nominee_name", K.Str), ("employeeNomineeRelation", "nominee_relation", K.Str), ("employeeRelegion", "religion", K.Str), ("employeeNationality", "nationality", K.Str),
        ("isBangladeshi", "bangladeshi", K.Str), ("employeeLocation", "location", K.Str), ("allowWebAccess", "web_access", K.Num),
        // the legacy also returned EmployeeWebPassword (column pwd, a plaintext password): NOT part of this API
        ("employeePlaceType", "ws_type", K.Str), ("employeePlaceTypeCode", "ws_code", K.Str), ("employeeJobPlacement", "jobPlace", K.StrRaw), ("employeeDepartment", "dept", K.Str),
        ("employeeDesignation", "desig", K.Str), ("employeeJobCode", "job_code", K.Str), ("employeeJobLocation", "location", K.Str), ("employeeCostCenterCode", "costcenter_code", K.Str),
        ("employeeCostCenterName", "costcenter", K.Str), ("employeeCategory", "emp_cat", K.Str), ("employeeGradeCategory", "grade_cat", K.Str), ("employeeGrade", "grade", K.Str),
        ("employeeGradeStep", "grade_step", K.Str), ("employeeJoinDate", "join_date", K.Date), ("employeeConfirmationDate", "confirm_date", K.DateNull), ("employeePFMembershipDate", "PF_date", K.DateNull),
        ("salaryBreakdown", "sal_brkdn_compliant", K.YesNo), ("employeeJobStatus", "job_status", K.Str), ("employeeCurrency", "currency", K.Str), ("employeeContinueSalaryProcess", "process_salary", K.Str),
        ("employeeFinallySettled", "finally_settled", K.Str), ("employeeSeparationDate", "separation_date", K.DateNull), ("clearanceTaken", "clearance_taken", K.YesNo),
        ("employeeSalarayCircle", "circle", K.Str), ("employeeTaxZone", "zone_city", K.Str), ("employeeTin", "TIN", K.Str), ("employeeStatus", "status", K.Str),
        ("employeeResidentialStatus", "res_status", K.Str), ("employeeEmployer", "employer", K.Str), ("paymentThroughBank", "cheque_pay", K.Num),
        ("employeeBank", "bank_name", K.Str), ("employeeBranch", "bank_branch", K.Str), ("employeeBankAccount", "bank_acc", K.Str), ("employeePercentOfTotal", "pct", K.DecNull),
        ("employeeCompanyBranch", "company_br", K.Str), ("employeeCompanyAccount", "company_acc", K.Str),
        ("employeeBank2", "bank_name2", K.Str), ("employeeBranch2", "bank_branch2", K.Str), ("employeeBankAccount2", "bank_acc2", K.Str), ("employeePercentOfTotal2", "pct2", K.DecNull),
        ("employeeCompanyBranch2", "company_br2", K.Str), ("employeeCompanyAccount2", "company_acc2", K.Str),
        ("employeeBank3", "bank_name3", K.Str), ("employeeBranch3", "bank_branch3", K.Str), ("employeeBankAccount3", "bank_acc3", K.Str), ("employeePercentOfTotal3", "pct3", K.DecNull),
        ("employeeCompanyBranch3", "company_br3", K.Str), ("employeeCompanyAccount3", "company_acc3", K.Str),
        ("employeeMobile", "mobile", K.Str), ("employeeTelOffice", "tel_off", K.Str), ("employeeTelResident", "tel_res", K.Str), ("employeeEmail", "email", K.Str), ("employeeWebAddress", "web", K.Str),
        ("employeeInsurence", "insurance_policy", K.Str), ("employeePlanClass", "plan_class", K.Str), ("employeePlaceOfBirth", "place_birth", K.Str), ("employeeHeight", "height", K.Str),
        ("employeeWeight", "weight", K.Str), ("employeeBloodGroup", "blood_gr", K.Str), ("employeePassportNo", "passport", K.Str), ("employeeNationalId", "National_ID", K.Str),
        ("employeeHighestDegree", "highest_degree", K.Str), ("employeeChildren", "cnt_children", K.Count), ("employeeRemarks", "rmk", K.Str),
    ];

    /// <summary>SP_GetAllEmployeeBasicInfo_TT_EMP(@companyCode): every employee of the company, each as the legacy EmployeeBasicInfo (without the web password).</summary>
    public async Task<List<Dictionary<string, object?>>> AllEmployeesAsync(string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SP_GetAllEmployeeBasicInfo_TT_EMP", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);

        var ordinals = Map.Select(m => r.GetOrdinal(m.Column)).ToArray();          // GetOrdinal: the first column of that name, as the legacy
        var rows = new List<Dictionary<string, object?>>();
        while (await r.ReadAsync(ct)) rows.Add(ReadRow(r, ordinals));
        return rows;
    }

    /// <summary>One row of the employee SPs the way FillDataRecordEmployeeBasicDetails reads it (without the web password).</summary>
    internal static Dictionary<string, object?> ReadRow(SqlDataReader r, int[] ordinals)
    {
        var row = new Dictionary<string, object?>(Map.Length);
        for (var i = 0; i < Map.Length; i++)
        {
            var o = ordinals[i];
            var isNull = r.IsDBNull(o);
            row[Map[i].Name] = Map[i].Kind switch
            {
                K.Str => isNull ? "" : r.GetString(o).Trim(),
                K.StrRaw => isNull ? "" : r.GetString(o),
                K.Date => r.GetDateTime(o),
                K.DateNull => isNull ? null : r.GetDateTime(o),
                K.Num => Convert.ToInt32(r.GetValue(o).ToString()) > 0,
                K.YesNo => r.GetString(o).Equals("YES"),
                K.DecNull => isNull ? null : r.GetDecimal(o),
                _ => Convert.ToInt32(isNull ? "0" : r.GetDecimal(o).ToString()),
            };
        }
        return row;
    }
}
