using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.EmployeeBasicInfoManager;

/// <summary>
/// The legacy BusinessEntities.EmployeeBasicInfo. The property names, their ORDER and the [DefaultValue]s are the legacy ones: the audit log compares the
/// properties in this order (ObjectComparator), so they must not be renamed or reordered.
/// </summary>
public class EmployeeBasicInfoModel
{
    public EmployeeBasicInfoModel()
    {
        foreach (var p in typeof(EmployeeBasicInfoModel).GetProperties())
            if (p.GetCustomAttribute<DefaultValueAttribute>() is { } d) p.SetValue(this, d.Value);
    }

    public string? EmployeeCompanyCode { get; set; }
    public string? EmployeeCode { get; set; }
    public string? EmployeeName { get; set; }
    public string? EmployeeGender { get; set; }
    public DateTime EmployeeDOB { get; set; }
    [DefaultValue(null)] public string? EmployeeMaritalStatus { get; set; }
    public string? EmployeeFatherName { get; set; }
    public string? EmployeeMotherName { get; set; }
    public string? EmployeeSpouseName { get; set; }
    public string? EmployeeSpouseOcupation { get; set; }
    public string? EmployeePresentAddress { get; set; }
    public string? EmployeePermanentAddress { get; set; }
    public string? EmployeeNomineeName { get; set; }
    public string? EmployeeNomineeRelation { get; set; }
    public string? EmployeeRelegion { get; set; }
    public string? EmployeeNationality { get; set; }
    public string? IsBangladeshi { get; set; }
    public bool AllowWebAccess { get; set; }
    public string? EmployeeWebPassword { get; set; }
    public bool ResetBrowsingStatus { get; set; }
    public int EmployeeDepartmentId { get; set; }
    public int EmployeeDesignationId { get; set; }
    public int EmployeeCostCenterId { get; set; }
    public int EmployeeJobLocationId { get; set; }
    public string? EmployeeLocation { get; set; }
    public string? EmployeePlaceType { get; set; }
    public string? EmployeePlaceTypeCode { get; set; }
    public string? EmployeeJobPlacement { get; set; }
    public string? EmployeeDepartment { get; set; }
    public string? EmployeeDesignation { get; set; }
    public string? EmployeeJobCode { get; set; }
    public string? EmployeeCostCenterCode { get; set; }
    public string? EmployeeCostCenterName { get; set; }
    public string? EmployeeJobLocation { get; set; }
    [DefaultValue("Permanent")] public string? EmployeeCategory { get; set; }
    public string? EmployeeGradeCategory { get; set; }
    public string? EmployeeGrade { get; set; }
    public string? EmployeeGradeStep { get; set; }
    public DateTime EmployeeJoinDate { get; set; }
    [DefaultValue(null)] public DateTime? EmployeeConfirmationDate { get; set; }
    [DefaultValue(null)] public DateTime? EmployeePFMembershipDate { get; set; }
    public bool SalaryBreakdown { get; set; }
    public string? EmployeeJobStatus { get; set; }
    [DefaultValue("BDT")] public string? EmployeeCurrency { get; set; }
    public string? EmployeeOfficeHour { get; set; }
    [DefaultValue("YES")] public string? EmployeeContinueSalaryProcess { get; set; }
    [DefaultValue("NO")] public string? EmployeeFinallySettled { get; set; }
    [DefaultValue(null)] public DateTime? EmployeeSeparationDate { get; set; }
    public bool ClearanceTaken { get; set; }
    public string? EmployeeSalarayCircle { get; set; }
    public string? EmployeeTaxZone { get; set; }
    public string? EmployeeTin { get; set; }
    public string? EmployeeStatus { get; set; }
    public string? EmployeeResidentialStatus { get; set; }
    public string? EmployeeEmployer { get; set; }
    [DefaultValue(true)] public bool PaymentThroughBank { get; set; }
    public string? EmployeeBank { get; set; }
    public string? EmployeeBranch { get; set; }
    public string? EmployeeCompanyBranch { get; set; }
    public string? EmployeeBankAccount { get; set; }
    public string? EmployeeCompanyAccount { get; set; }
    public decimal EmployeePercentOfTotal { get; set; }
    public string? BankRoutingNo1 { get; set; }
    public string? EmployeeBank2 { get; set; }
    public string? EmployeeBranch2 { get; set; }
    public string? EmployeeCompanyBranch2 { get; set; }
    public string? EmployeeBankAccount2 { get; set; }
    public string? EmployeeCompanyAccount2 { get; set; }
    public decimal EmployeePercentOfTotal2 { get; set; }
    public string? BankRoutingNo2 { get; set; }
    public string? EmployeeBank3 { get; set; }
    public string? EmployeeBranch3 { get; set; }
    public string? EmployeeCompanyBranch3 { get; set; }
    public string? EmployeeBankAccount3 { get; set; }
    public string? EmployeeCompanyAccount3 { get; set; }
    public decimal EmployeePercentOfTotal3 { get; set; }
    public string? BankRoutingNo3 { get; set; }
    public string? EmployeeMobile { get; set; }
    public string? EmployeeTelOffice { get; set; }
    public string? EmployeeTelResident { get; set; }
    public string? EmployeeEmail { get; set; }
    public string? EmployeeWebAddress { get; set; }
    public string? EmployeeInsurence { get; set; }
    public string? EmployeePlanClass { get; set; }
    public string? EmployeePlaceOfBirth { get; set; }
    public string? EmployeeHeight { get; set; }
    public string? EmployeeWeight { get; set; }
    public string? EmployeeBloodGroup { get; set; }
    public string? EmployeePassportNo { get; set; }
    public string? EmployeeNationalId { get; set; }
    public string? EmployeeHighestDegree { get; set; }
    public int EmployeeChildren { get; set; }
    public string? EmployeeRemarks { get; set; }
}

/// <summary>
/// EmployeeBasicInfoManager.SaveEmployeeBasicInfo + EmployeeDB.SaveEmployeeBasicInfo, same to same:
///   SetEmployeeObjectValue (ids and job code from the company database, company code of the admin, IsBangladeshi) -> the old row (SP_GetSingleEmployeeBasicInfo_TT_EMP)
///   -> one transaction: audit log rows (old row: one 'M' row per changed property, in property order; new employee: one 'A' row with the whole object)
///      + SP_InsertUpdateEmployeeBasicInfo_TT_EMP -> commit.
/// Any error inside the transaction rolls it back and answers "Error: ..." (the legacy text).
/// </summary>
public class EmployeeSaveService
{
    private readonly IConfiguration _config;
    public EmployeeSaveService(IConfiguration config) => _config = config;

    private static readonly CultureInfo LegacyCulture = CultureInfo.GetCultureInfo("en-US");     // the legacy server wrote ToString() in this culture

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static async Task<int> IdAsync(SqlConnection conn, string sql, CancellationToken ct, params (string, object?)[] p)
    {
        await using var cmd = new SqlCommand(sql, conn);
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, (object?)v ?? DBNull.Value);
        var data = await cmd.ExecuteScalarAsync(ct);
        return data != null && data != DBNull.Value ? int.Parse(data.ToString()!) : -1;
    }

    /// <summary>EmployeeBasicInfoManager.SetEmployeeObjectValue.</summary>
    internal async Task SetEmployeeObjectValueAsync(SqlConnection conn, EmployeeBasicInfoModel e, string companyCode, CancellationToken ct)
    {
        await using (var cmd = new SqlCommand("SELECT job_code FROM ADM_JOBS WHERE company_code=@company_code", conn))
        {
            cmd.Parameters.AddWithValue("@company_code", companyCode);
            var data = await cmd.ExecuteScalarAsync(ct);
            e.EmployeeJobCode = data != null ? data.ToString() : string.Empty;                          // legacy GetJobCodeNew
        }
        e.EmployeeDesignationId = await IdAsync(conn, "SELECT id FROM designations WHERE name=@name", ct, ("@name", e.EmployeeDesignation));
        e.EmployeeDepartmentId = await IdAsync(conn, "SELECT id FROM departments WHERE name=@name", ct, ("@name", e.EmployeeDepartment));
        e.EmployeeCostCenterId = await IdAsync(conn, "SELECT id FROM cost_centers WHERE name=@name and code=@code", ct, ("@name", e.EmployeeCostCenterName), ("@code", e.EmployeeCostCenterCode));
        e.EmployeeJobLocationId = await IdAsync(conn, "SELECT id FROM locations WHERE name=@name", ct, ("@name", e.EmployeeJobLocation));
        e.EmployeeCompanyCode = companyCode;
        if (e.EmployeeDesignationId == -1) e.EmployeeDesignation = string.Empty;
        if (e.EmployeeDepartmentId == -1) e.EmployeeDepartment = string.Empty;
        if (e.EmployeeJobLocationId == -1) e.EmployeeJobLocation = string.Empty;
        if (e.EmployeeCostCenterId == -1) { e.EmployeeCostCenterCode = string.Empty; e.EmployeeCostCenterName = string.Empty; }
        e.IsBangladeshi = e.EmployeeNationality!.ToUpper().Equals("BANGLADESHI") ? "YES" : "NO";      // legacy: NullReference when the nationality is missing
    }

    /// <summary>EmployeeDB.IsEmployeeExist: the stored row as the legacy fill reads it (plus the web password, which only the save needs).</summary>
    private static async Task<EmployeeBasicInfoModel?> GetOldAsync(SqlConnection conn, string companyCode, string? code, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("SP_GetSingleEmployeeBasicInfo_TT_EMP", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@code", (object?)code ?? DBNull.Value);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        EmployeeBasicInfoModel? old = null;
        var ordinals = EmployeeBasicInfoService.Map.Select(m => r.GetOrdinal(m.Column)).ToArray();
        var pwd = r.GetOrdinal("pwd");
        while (await r.ReadAsync(ct))
        {
            old = new EmployeeBasicInfoModel();
            foreach (var (name, value) in EmployeeBasicInfoService.ReadRow(r, ordinals))
            {
                var prop = typeof(EmployeeBasicInfoModel).GetProperty(char.ToUpperInvariant(name[0]) + name[1..])!;
                if (value is not null) prop.SetValue(old, value);              // a null decimal / date keeps the property default, as the legacy
            }
            old.EmployeeWebPassword = r.IsDBNull(pwd) ? "" : r.GetString(pwd).Trim();
        }
        return old;
    }

    /// <summary>ObjectComparator.Compare: every property in declaration order; unequal by object.Equals (null and "" differ).</summary>
    private static List<(string Name, object? Old, object? New)> Compare(EmployeeBasicInfoModel o, EmployeeBasicInfoModel n)
    {
        var diff = new List<(string, object?, object?)>();
        foreach (var p in typeof(EmployeeBasicInfoModel).GetProperties())
        {
            var a = p.GetValue(o); var b = p.GetValue(n);
            if (!Equals(a, b)) diff.Add((p.Name, a, b));
        }
        return diff;
    }

    internal static string Text(object v) => v is IFormattable f ? f.ToString(null, LegacyCulture) : v.ToString()!;

    internal static async Task AuditAsync(SqlCommand cmd, string user, string empCode, string companyCode, char type, string column, string? original, string newValue, CancellationToken ct, string table = "TT_EMP")
    {
        cmd.Parameters.Clear();
        cmd.CommandText = "sp_InsertAuditLog";
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.AddWithValue("@UserID", user);
        cmd.Parameters.AddWithValue("@EventDateUTC", DateTime.Now.Date);                    // legacy: local date, named UTC
        cmd.Parameters.AddWithValue("@EventType", type.ToString());
        cmd.Parameters.AddWithValue("@TableName", table);
        cmd.Parameters.AddWithValue("@EmpCode", empCode);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@ColumnName", column);
        cmd.Parameters.AddWithValue("@OriginalValue", (object?)original ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@NewValue", newValue);
        var n = await cmd.ExecuteNonQueryAsync(ct);
        if (n == 0) throw new DBConcurrencyException("Can't insert audit data as it has been updated by someone else");
        cmd.Parameters.Clear();
    }

    private static object Db(object? v) => v ?? DBNull.Value;

    /// <summary>EmployeeDB.AddParameterForSaveEmployeeBasicInfo.</summary>
    internal static void AddSaveParameters(SqlCommand c, EmployeeBasicInfoModel e)
    {
        void P(string n, object? v) => c.Parameters.AddWithValue(n, Db(v));
        P("@company_code", e.EmployeeCompanyCode); P("@code", e.EmployeeCode); P("@ename", e.EmployeeName); P("@gender", e.EmployeeGender);
        P("@birth_date", e.EmployeeDOB); P("@marital_status", e.EmployeeMaritalStatus); P("@father", e.EmployeeFatherName); P("@mother", e.EmployeeMotherName);
        P("@spouse", e.EmployeeSpouseName); P("@spouse_occup", e.EmployeeSpouseOcupation); P("@addr", e.EmployeePresentAddress); P("@addr_perm", e.EmployeePermanentAddress);
        P("@nominee_name", e.EmployeeNomineeName); P("@nominee_relation", e.EmployeeNomineeRelation); P("@religion", e.EmployeeRelegion); P("@nationality", e.EmployeeNationality);
        P("@bangladeshi", e.IsBangladeshi); P("@web_access", e.AllowWebAccess); P("@pwd", e.EmployeeWebPassword); P("@ws_type", e.EmployeePlaceType);
        P("@ws_code", e.EmployeePlaceTypeCode); P("@ws_name", e.EmployeeDepartment); P("@dept", e.EmployeeDepartment); P("@dept_id", e.EmployeeDepartmentId);
        P("@desig", e.EmployeeDesignation); P("@desig_id", e.EmployeeDesignationId); P("@location", e.EmployeeJobLocation); P("@location_id", e.EmployeeJobLocationId);
        P("@job_code", e.EmployeeJobCode); P("@costcenter_code", e.EmployeeCostCenterCode); P("@costcenter", e.EmployeeCostCenterName); P("@costcenter_id", e.EmployeeCostCenterId);
        P("@emp_cat", e.EmployeeCategory); P("@grade_cat", e.EmployeeGradeCategory); P("@grade", e.EmployeeGrade); P("@grade_step", e.EmployeeGradeStep);
        P("@join_date", e.EmployeeJoinDate); P("@confirm_date", e.EmployeeConfirmationDate); P("@PF_date", e.EmployeePFMembershipDate);
        P("@sal_brkdn_compliant", e.SalaryBreakdown ? "YES" : "NO"); P("@job_status", e.EmployeeJobStatus); P("@currency", e.EmployeeCurrency);
        P("@process_salary", e.EmployeeContinueSalaryProcess); P("@finally_settled", e.EmployeeFinallySettled); P("@separation_date", e.EmployeeSeparationDate);
        P("@clearance_taken", e.ClearanceTaken ? "YES" : "NO"); P("@circle", e.EmployeeSalarayCircle); P("@zone_city", e.EmployeeTaxZone); P("@TIN", e.EmployeeTin);
        P("@status", e.EmployeeStatus); P("@res_status", e.EmployeeResidentialStatus); P("@employer", e.EmployeeEmployer); P("@cheque_pay", e.PaymentThroughBank ? 1 : 0);
        P("@bank_name", e.EmployeeBank); P("@bank_branch", e.EmployeeBranch); P("@bank_acc", e.EmployeeBankAccount); P("@pct", e.EmployeePercentOfTotal);
        P("@company_br", e.EmployeeCompanyBranch); P("@company_acc", e.EmployeeCompanyAccount);
        P("@bank_name2", e.EmployeeBank2); P("@bank_branch2", e.EmployeeBranch2); P("@bank_acc2", e.EmployeeBankAccount2); P("@pct2", e.EmployeePercentOfTotal2);
        P("@company_br2", e.EmployeeCompanyBranch2); P("@company_acc2", e.EmployeeCompanyAccount2);
        P("@bank_name3", e.EmployeeBank3); P("@bank_branch3", e.EmployeeBranch3); P("@bank_acc3", e.EmployeeBankAccount3); P("@pct3", e.EmployeePercentOfTotal3);
        P("@company_br3", e.EmployeeCompanyBranch3); P("@company_acc3", e.EmployeeCompanyAccount3);
        P("@tel_off", e.EmployeeTelOffice); P("@tel_res", e.EmployeeTelResident); P("@email", e.EmployeeEmail); P("@web", e.EmployeeWebAddress);
        P("@insurance_policy", e.EmployeeInsurence); P("@plan_class", e.EmployeePlanClass); P("@place_birth", e.EmployeePlaceOfBirth); P("@height", e.EmployeeHeight);
        P("@weight", e.EmployeeWeight); P("@blood_gr", e.EmployeeBloodGroup); P("@passport", e.EmployeePassportNo); P("@National_ID", e.EmployeeNationalId);
        P("@highest_degree", e.EmployeeHighestDegree); P("@cnt_children", e.EmployeeChildren); P("@rmk", e.EmployeeRemarks);
        // @mobile is not a parameter of the legacy save (the legacy never wrote it)
    }

    /// <summary>"True" when saved, "Error: ..." when the transaction failed (the legacy answers).</summary>
    public async Task<string> SaveAsync(string domain, string companyCode, string userName, EmployeeBasicInfoModel e, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);

        // legacy: UserCompanyInfo.CompanyCode is the code stored in TT_COMPANIES (the token carries the code as it was typed at login, any case)
        await using (var cc = new SqlCommand("SELECT code FROM TT_COMPANIES WHERE code=@code", conn))
        {
            cc.Parameters.AddWithValue("@code", companyCode);
            if (await cc.ExecuteScalarAsync(ct) is string stored) companyCode = stored.Trim();
        }
        await SetEmployeeObjectValueAsync(conn, e, companyCode, ct);
        var old = await GetOldAsync(conn, e.EmployeeCompanyCode!, e.EmployeeCode, ct);
        // the web password is not part of the JSON the API sends out (see step 4a): an update that does not send it keeps the stored one
        if (old is not null && string.IsNullOrEmpty(e.EmployeeWebPassword)) e.EmployeeWebPassword = old.EmployeeWebPassword;

        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            if (old is not null)
            {
                foreach (var (name, oldValue, newValue) in Compare(old, e))
                    await AuditAsync(cmd, userName, e.EmployeeCode!, e.EmployeeCompanyCode!, 'M', name,
                        oldValue?.ToString() is null ? null : Text(oldValue),
                        newValue is null ? throw new InvalidOperationException("Object reference not set to an instance of an object.") : Text(newValue), ct);
            }
            else
            {
                await AuditAsync(cmd, userName, e.EmployeeCode!, e.EmployeeCompanyCode!, 'A', "EmployeeBasicInfo", null, JsonSerializer.Serialize(e), ct);
            }

            cmd.CommandText = "SP_InsertUpdateEmployeeBasicInfo_TT_EMP";
            cmd.CommandType = CommandType.StoredProcedure;
            AddSaveParameters(cmd, e);
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            try { await tx.RollbackAsync(CancellationToken.None); } catch { /* already rolled back */ }
            return $"Error: {ex.Message}";
        }
        return true.ToString();
    }
}
