using System.Data;
using System.Globalization;
using System.Reflection;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.EmployeeJobDB;

// The legacy BCSHRS.Model classes of the job-info page. The property names and their ORDER are the legacy ones: the audit log compares the properties in this order.
public class TransferModel
{
    public string? CompanyCode { get; set; }
    public string? EmpCode { get; set; }
    public string? Desig { get; set; }
    public string? Dept { get; set; }
    public string? WsType { get; set; }
    public string? WsName { get; set; }
    public string? WsCode { get; set; }
    public string? JobCode { get; set; }
    public string? Grade { get; set; }
    public string? GradeCategory { get; set; }
    public string? GradeStep { get; set; }
    public string? ActType { get; set; }
    public string? Rmk { get; set; }
    public DateTime ActDate { get; set; }
    public DateTime EffDate { get; set; }
}

public class EarningModel
{
    public string? CompanyCode { get; set; }
    public string? EmpCode { get; set; }
    public string? CompCode { get; set; }
    public string? CompName { get; set; }
    public decimal CashAmount { get; set; }
    public string? NonCash { get; set; }
    public decimal NonCashAmount { get; set; }
    public string? Remarks { get; set; }
    public bool Monthly { get; set; }
}

public class JobInfoModel
{
    public bool AddTransfer { get; set; }
    public TransferModel? Transfer { get; set; }
    public bool AddEarning { get; set; }
    public List<EarningModel>? Earnings { get; set; }
    public bool AddDeduction { get; set; }
    public DeductionModel? Deduction { get; set; }
    public decimal GrossSalary { get; set; }
}

public class DeductionModel
{
    public string? CompanyCode { get; set; }
    public string? EmpCode { get; set; }
    public string? DeductionTax { get; set; }
    public decimal ded_tax { get; set; }
    public bool OptionDeductionTax { get; set; }
    public string? DeductionLoanGeneral { get; set; }
    public decimal ded_loan_gen { get; set; }
    public bool OptionDeductionLoanGeneral { get; set; }
    public string? DeductionLoanPF { get; set; }
    public decimal ded_loan_PF { get; set; }
    public bool OptionDeductionLoanPF { get; set; }
    public string? DeductionAdvance { get; set; }
    public decimal ded_adv { get; set; }
    public bool OptionDeductionAdvance { get; set; }
    public string? DeductionPF { get; set; }
    public decimal ded_PF { get; set; }
    public bool OptionDeductionPF { get; set; }
    public string? DeductionOthers { get; set; }
    public decimal ded_oths { get; set; }
    public bool OptionDeductionOthers { get; set; }
    public string? DeductionPenalty { get; set; }
    public decimal ded_penalty { get; set; }
    public bool OptionDeductionPenalty { get; set; }
    public string? DeductionAbsence { get; set; }
    public decimal ded_absence { get; set; }
    public bool OptionDeductionAbsence { get; set; }
    public string? DeductionLunch { get; set; }
    public decimal ded_lunch { get; set; }
    public bool OptionDeductionLunch { get; set; }
    public string? DeductionTransport { get; set; }
    public decimal ded_transport { get; set; }
    public bool OptionDeductionTransport { get; set; }
    public string? DeductionInsurance { get; set; }
    public decimal ded_insurance { get; set; }
    public bool OptionDeductionInsurance { get; set; }
    public string? Deduction1 { get; set; }
    public decimal ded_1 { get; set; }
    public bool OptionDeduction1 { get; set; }
    public string? Deduction2 { get; set; }
    public decimal ded_2 { get; set; }
    public bool OptionDeduction2 { get; set; }
    public string? Deduction3 { get; set; }
    public decimal ded_3 { get; set; }
    public bool OptionDeduction3 { get; set; }
    public string? Deduction4 { get; set; }
    public decimal ded_4 { get; set; }
    public bool OptionDeduction4 { get; set; }
    public string? Deduction5 { get; set; }
    public decimal ded_5 { get; set; }
    public bool OptionDeduction5 { get; set; }
    public string? Deduction6 { get; set; }
    public decimal ded_6 { get; set; }
    public bool OptionDeduction6 { get; set; }
    public string? Deduction7 { get; set; }
    public decimal ded_7 { get; set; }
    public bool OptionDeduction7 { get; set; }
    public string? Deduction8 { get; set; }
    public decimal ded_8 { get; set; }
    public bool OptionDeduction8 { get; set; }
    public string? Deduction9 { get; set; }
    public decimal ded_9 { get; set; }
    public bool OptionDeduction9 { get; set; }
    public string? Deduction10 { get; set; }
    public decimal ded_10 { get; set; }
    public bool OptionDeduction10 { get; set; }
    public string? Deduction11 { get; set; }
    public decimal ded_11 { get; set; }
    public bool OptionDeduction11 { get; set; }
    public string? Deduction12 { get; set; }
    public decimal ded_12 { get; set; }
    public bool OptionDeduction12 { get; set; }
    public string? Deduction13 { get; set; }
    public decimal ded_13 { get; set; }
    public bool OptionDeduction13 { get; set; }
    public string? Deduction14 { get; set; }
    public decimal ded_14 { get; set; }
    public bool OptionDeduction14 { get; set; }
    public string? Deduction15 { get; set; }
    public decimal ded_15 { get; set; }
    public bool OptionDeduction15 { get; set; }
}

/// <summary>
/// EmployeeController.AddJobInfo, same to same (the legacy order and its quirks):
///  1. the employee (current job info), the old transfer / deduction / earnings are read;
///  2. when AddEarning: sp_updateEmployeeGrossSalary (writes the employee's OWN current gross) and sp_DeleteEmployeeEarning run first, each on its own connection, OUTSIDE the transaction;
///  3. one transaction: transfer (sp_InsertUpdateTT_EMP_TRANSFER + audit rows of table TT_EMP_TRANSFER), deduction (sp_UpdateEmployeeDeduction + audit rows of TT_EMP),
///     earnings (sp_CreateEarning for every row + audit rows of TT_EMP_SAL for a changed cash / non-cash amount);
///  4. any exception rolls the transaction back and its message is the answer (the earnings deleted in step 2 stay deleted, as in the legacy).
/// </summary>
public class EmployeeJobSaveService
{
    private readonly IConfiguration _config;
    private readonly EmployeeJobService _read;
    public EmployeeJobSaveService(IConfiguration config, EmployeeJobService read) { _config = config; _read = read; }

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static object Db(object? v) => v ?? DBNull.Value;

    /// <summary>ObjectComparator.Compare: every property in declaration order; unequal by object.Equals. A null old object fails like the legacy (reflection on a null target).</summary>
    private static List<(string Name, object? Old, object? New)> Compare<T>(T? o, T n) where T : class
    {
        if (o is null) throw new TargetException("Non-static method requires a target.");
        var diff = new List<(string, object?, object?)>();
        foreach (var p in typeof(T).GetProperties())
        {
            var a = p.GetValue(o); var b = p.GetValue(n);
            if (!Equals(a, b)) diff.Add((p.Name, a, b));
        }
        return diff;
    }

    private static T FromDictionary<T>(Dictionary<string, object?> d) where T : new()
    {
        var t = new T();
        foreach (var (key, value) in d)
        {
            var p = typeof(T).GetProperties().FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
            if (p is not null && value is not null) p.SetValue(t, value);
        }
        return t;
    }

    private static string? Original(object? v) => v?.ToString() is null ? null : EmployeeSaveService.Text(v);
    private static string NewText(object? v) => v is null ? throw new InvalidOperationException("Object reference not set to an instance of an object.") : EmployeeSaveService.Text(v);

    /// <summary>EmployeeController.GetFieldNameForDeduction: the DeductionDBFieldName constant whose value is the column ("ded_1" -> "ded_cap_1" -> the company's caption).</summary>
    private static string DeductionFieldName(string fieldName, JobCompanyInfo company)
    {
        var map = new Dictionary<string, string>
        {
            ["ded_tax"] = "Tax", ["ded_loan_gen"] = "Loan", ["ded_loan_PF"] = "LoanPF", ["ded_adv"] = "Adv", ["ded_PF"] = "PF", ["ded_penalty"] = "Penalty", ["ded_absence"] = "Absence",
            ["ded_lunch"] = "Lunch", ["ded_transport"] = "Transport", ["ded_insurance"] = "Insurance", ["ded_oths"] = "Others",
        };
        for (var i = 1; i <= 15; i++) map[$"ded_{i}"] = $"ded_cap_{i}";
        if (!map.TryGetValue(fieldName, out var value)) return string.Empty;
        return company.Captions.TryGetValue(value, out var caption) ? caption ?? string.Empty : value;      // a CompanyInformation property of that name = the caption
    }

    // ---- EmployeeJobDB (the SQL side) ---------------------------------------------------------------------------------------------------------------------
    private static TransferModel FillTransfer(SqlDataReader r) => new()
    {
        EmpCode = r.GetString(r.GetOrdinal("emp_code")), CompanyCode = r.GetString(r.GetOrdinal("company_code")), Desig = r.GetString(r.GetOrdinal("desig")),
        Dept = r.GetString(r.GetOrdinal("dept")), WsCode = r.GetString(r.GetOrdinal("ws_code")), WsType = r.GetString(r.GetOrdinal("ws_type")), WsName = r.GetString(r.GetOrdinal("ws_name")),
        GradeCategory = r.GetString(r.GetOrdinal("grade_cat")), Grade = r.GetString(r.GetOrdinal("grade")), GradeStep = r.GetString(r.GetOrdinal("grade_step")),
        JobCode = r.GetString(r.GetOrdinal("job_code")), ActType = r.GetString(r.GetOrdinal("act_type")), ActDate = r.GetDateTime(r.GetOrdinal("act_date")),
        EffDate = r.GetDateTime(r.GetOrdinal("eff_date")), Rmk = r.GetString(r.GetOrdinal("rmk")),
    };

    private async Task<TransferModel?> GetTransferAsync(string domain, string companyCode, string? empCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_GetTransferPromotionInfo", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode);
        cmd.Parameters.AddWithValue("@empCode", Db(empCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? FillTransfer(r) : null;
    }

    /// <summary>EmployeeJobDB.CreateTransfer: the SP answers the stored row. The dates go through the legacy "yyyy-MM-dd hh:mm:ss" (12-hour clock, no AM/PM) round trip.</summary>
    private static async Task<TransferModel?> CreateTransferAsync(SqlCommand cmd, TransferModel t, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = "sp_InsertUpdateTT_EMP_TRANSFER";
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.AddWithValue("@emp_code", Db(t.EmpCode)); cmd.Parameters.AddWithValue("@company_code", Db(t.CompanyCode)); cmd.Parameters.AddWithValue("@desig", Db(t.Desig));
        cmd.Parameters.AddWithValue("@dept", Db(t.Dept)); cmd.Parameters.AddWithValue("@ws_type", Db(t.WsType)); cmd.Parameters.AddWithValue("@ws_name", Db(t.WsName));
        cmd.Parameters.AddWithValue("@grade_cat", Db(t.GradeCategory)); cmd.Parameters.AddWithValue("@grade", Db(t.Grade)); cmd.Parameters.AddWithValue("@grade_step", Db(t.GradeStep));
        cmd.Parameters.AddWithValue("@act_type", Db(t.ActType)); cmd.Parameters.AddWithValue("@rmk", Db(t.Rmk));
        cmd.Parameters.AddWithValue("@act_date", DateTime.Parse(t.ActDate.ToString("yyyy-MM-dd hh:mm:ss", Invariant), Invariant));
        cmd.Parameters.AddWithValue("@eff_date", DateTime.Parse(t.EffDate.ToString("yyyy-MM-dd hh:mm:ss", Invariant), Invariant));
        TransferModel? result = null;
        await using (var r = await cmd.ExecuteReaderAsync(ct)) { if (await r.ReadAsync(ct)) result = FillTransfer(r); }
        cmd.Parameters.Clear();
        return result;
    }

    private async Task UpdateGrossSalaryAsync(string domain, string? empCode, string? companyCode, decimal gross, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_updateEmployeeGrossSalary", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@emp_code", Db(empCode)); cmd.Parameters.AddWithValue("@company_code", Db(companyCode)); cmd.Parameters.AddWithValue("@gross_sal", gross);
        if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new DBConcurrencyException("Can't insert transfer data as it has been updated by someone else");
    }

    private async Task DeleteEarningsAsync(string domain, string companyCode, string? empCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("sp_DeleteEmployeeEarning", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", companyCode); cmd.Parameters.AddWithValue("@empCode", Db(empCode));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task CreateEarningAsync(SqlCommand cmd, EarningModel e, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = "sp_CreateEarning";
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.AddWithValue("@company_code", Db(e.CompanyCode)); cmd.Parameters.AddWithValue("@emp_code", Db(e.EmpCode)); cmd.Parameters.AddWithValue("@comp_code", Db(e.CompCode));
        cmd.Parameters.AddWithValue("@cash_amt", e.CashAmount); cmd.Parameters.AddWithValue("@noncash", Db(e.NonCash)); cmd.Parameters.AddWithValue("@noncash_amt", e.NonCashAmount);
        cmd.Parameters.AddWithValue("@RMK", Db(e.Remarks));
        if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new DBConcurrencyException("Can't insert earning data as it has been updated by someone else");
        cmd.Parameters.Clear();
    }

    private static async Task UpdateDeductionAsync(SqlCommand cmd, DeductionModel d, CancellationToken ct)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = "sp_UpdateEmployeeDeduction";
        cmd.CommandType = CommandType.StoredProcedure;
        cmd.Parameters.AddWithValue("@company_code", Db(d.CompanyCode)); cmd.Parameters.AddWithValue("@code", Db(d.EmpCode));
        cmd.Parameters.AddWithValue("@ded_tax", d.ded_tax); cmd.Parameters.AddWithValue("@ded_loan_gen", d.ded_loan_gen); cmd.Parameters.AddWithValue("@ded_loan_PF", d.ded_loan_PF);
        cmd.Parameters.AddWithValue("@ded_adv", d.ded_adv); cmd.Parameters.AddWithValue("@ded_PF", d.ded_PF); cmd.Parameters.AddWithValue("@ded_oths", d.ded_oths);
        cmd.Parameters.AddWithValue("@ded_penalty", d.ded_penalty); cmd.Parameters.AddWithValue("@ded_absence", d.ded_absence); cmd.Parameters.AddWithValue("@ded_lunch", d.ded_lunch);
        cmd.Parameters.AddWithValue("@ded_transport", d.ded_transport); cmd.Parameters.AddWithValue("@ded_insurance", d.ded_insurance);
        cmd.Parameters.AddWithValue("@ded_1", d.ded_1); cmd.Parameters.AddWithValue("@ded_2", d.ded_2); cmd.Parameters.AddWithValue("@ded_3", d.ded_3); cmd.Parameters.AddWithValue("@ded_4", d.ded_4);
        cmd.Parameters.AddWithValue("@ded_5", d.ded_5); cmd.Parameters.AddWithValue("@ded_6", d.ded_6); cmd.Parameters.AddWithValue("@ded_7", d.ded_7); cmd.Parameters.AddWithValue("@ded_8", d.ded_8);
        cmd.Parameters.AddWithValue("@ded_9", d.ded_9); cmd.Parameters.AddWithValue("@ded_10", d.ded_10); cmd.Parameters.AddWithValue("@ded_11", d.ded_11); cmd.Parameters.AddWithValue("@ded_12", d.ded_12);
        cmd.Parameters.AddWithValue("@ded_13", d.ded_13); cmd.Parameters.AddWithValue("@ded_14", d.ded_14); cmd.Parameters.AddWithValue("@ded_15", d.ded_15);
        if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new DBConcurrencyException("Can't update deduction data.");
        cmd.Parameters.Clear();
    }

    /// <summary>"1" when saved, otherwise the message of the exception (the legacy answers).</summary>
    public async Task<string> AddJobInfoAsync(string domain, string loginCompanyCode, string userName, JobInfoModel j, CancellationToken ct)
    {
        SqlTransaction? tx = null;
        try
        {
            var company = await _read.CompanyInfoAsync(domain, loginCompanyCode, ct) ?? throw new InvalidOperationException("Company not found.");
            var code = company.Code;
            j.Transfer!.CompanyCode = code;                                    // legacy: NullReference when the transfer part is missing
            var empCode = j.Transfer.EmpCode;

            var lEmployee = (await _read.EmployeesAsync(domain, code, EmployeeJobService.CodeWhere(empCode), ct))?.FirstOrDefault();
            TransferModel? eTransfer = null; DeductionModel? oldDeduction = null; List<EarningModel>? oldList = null;
            if (j.AddTransfer) eTransfer = await GetTransferAsync(domain, code, empCode, ct);
            if (j.AddDeduction) oldDeduction = FromDictionary<DeductionModel>(await _read.DeductionAsync(domain, company, empCode, ct));
            if (j.AddEarning)
            {
                await UpdateGrossSalaryAsync(domain, (string?)lEmployee!["employeeCode"], (string?)lEmployee["companyCode"], (decimal)lEmployee["grossSalary"]!, ct);
                oldList = (await _read.EarningsAsync(domain, code, company.IncomeYear, empCode, ct))?.Select(FromDictionary<EarningModel>).ToList();
                await DeleteEarningsAsync(domain, code, empCode, ct);
            }

            await using var conn = Open(domain);
            await conn.OpenAsync(ct);
            tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;

            if (j.AddTransfer)
            {
                var nTransfer = j.Transfer;
                nTransfer.Dept = nTransfer.WsName!.Split('>')[2].Trim();                 // legacy: IndexOutOfRange when the name has no two '>'
                if (eTransfer is null)
                    eTransfer = new TransferModel
                    {
                        CompanyCode = nTransfer.CompanyCode, Dept = (string?)lEmployee!["dept"], Desig = (string?)lEmployee["employeeDesignation"], EmpCode = nTransfer.EmpCode,
                        Grade = (string?)lEmployee["grade"], GradeCategory = (string?)lEmployee["gradeCategory"], GradeStep = (string?)lEmployee["gradeStep"], JobCode = (string?)lEmployee["jobCode"],
                        WsCode = (string?)lEmployee["wsCode"], WsName = (string?)lEmployee["wsName"], WsType = (string?)lEmployee["wsTYpe"],
                    };
                var iTransfer = await CreateTransferAsync(cmd, nTransfer, ct);
                foreach (var (name, o, n) in Compare(eTransfer, iTransfer!))
                    await EmployeeSaveService.AuditAsync(cmd, userName, iTransfer!.EmpCode!, iTransfer.CompanyCode!, 'M', name, Original(o), NewText(n), ct, "TT_EMP_TRANSFER");
            }

            if (j.AddDeduction)
            {
                var newDeduction = j.Deduction!;
                newDeduction.CompanyCode = j.Transfer.CompanyCode;
                newDeduction.EmpCode = j.Transfer.EmpCode;
                var diff = Compare(oldDeduction, newDeduction);
                await UpdateDeductionAsync(cmd, newDeduction, ct);
                foreach (var (name, o, n) in diff)
                    await EmployeeSaveService.AuditAsync(cmd, userName, j.Transfer.EmpCode!, j.Transfer.CompanyCode!, 'M', DeductionFieldName(name, company), Original(o), NewText(n), ct, "TT_EMP");
            }

            if (j.AddEarning)
            {
                foreach (var earning in j.Earnings!)
                {
                    earning.CompanyCode = j.Transfer.CompanyCode;
                    earning.EmpCode = j.Transfer.EmpCode;
                    await CreateEarningAsync(cmd, earning, ct);
                    var old = oldList!.Find(c => c.CompCode == earning.CompCode);              // legacy: NullReference when the employee had no earnings
                    foreach (var (name, o, n) in Compare(old, earning))
                        if (name is "CashAmount" or "NonCashAmount")
                            await EmployeeSaveService.AuditAsync(cmd, userName, j.Transfer.EmpCode!, j.Transfer.CompanyCode!, 'M', earning.CompName ?? "", Original(o), NewText(n), ct, "TT_EMP_SAL");
                }
            }

            await tx.CommitAsync(ct);
            return "1";
        }
        catch (Exception ex)
        {
            if (tx is not null) { try { await tx.RollbackAsync(CancellationToken.None); } catch { /* already rolled back */ } }
            return ex.Message;
        }
    }
}
