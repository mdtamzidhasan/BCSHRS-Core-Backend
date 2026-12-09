using System.Data;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.SalaryComponentManager;

public record ComponentGroupRow(int Id, string GroupId, string GroupName);

/// <summary>The tables and stored procedures of one kind of component group (the legacy controller used one method pair per kind).</summary>
public record ComponentGroupKind(string ListProcedure, string SaveProcedure, string GroupTable, string LogTable)
{
    /// <summary>Sorting / mapping pages (8.2, 8.4): the SPs that read and write the saved sorting and the group mapping of this kind.</summary>
    public string SortedProcedure { get; init; } = "";
    public string SaveSortedProcedure { get; init; } = "";
    public string LogSelectProcedure { get; init; } = "";
    public string LogInsertProcedure { get; init; } = "";
    public bool IsDeduction { get; init; }

    /// <summary>Salary components: SalaryComponentController.GetSalaryItemGroup / CreateGroup.</summary>
    public static readonly ComponentGroupKind Salary = new("user_SelectSalaryCompGroup", "user_SalCompGroupInsertUpdateSingleItem", "TT_SAL_COMP_GROUP", "TT_SAL_COMP_GROUP_LOG")
    {
        SortedProcedure = "User_SelectSortedSalaryComp", SaveSortedProcedure = "user_UpdateSortedSalaryComp", LogSelectProcedure = "user_SelectSalCompGroupLog", LogInsertProcedure = "user_SalCompGroupLogInsertUpdateSingleItem",
    };

    /// <summary>Deduction components: GetDedcutionItemGroup / CreateDeductionGroup (tables as the stored procedures name them, including the double underscore of the group table).</summary>
    public static readonly ComponentGroupKind Deduction = new("user_SelectDeductionCompGroup", "user_DeductionCompGroupInsertUpdateSingleItem", "TT__DEDUCTION_COMP_GROUP", "TT_DEDUCTION_COMP_GROUP_LOG")
    {
        SortedProcedure = "User_SelectSortedDedeuctComp", SaveSortedProcedure = "user_UpdateSortedDeductionComp", LogSelectProcedure = "user_SelectDeductionCompGroupLog", LogInsertProcedure = "user_DeductionCompGroupLogInsertUpdateSingleItem", IsDeduction = true,
    };
}

/// <summary>
/// Step 8.1: the group pages of the "Component Mgmt" menu (SalaryComp/SalCompGroup.aspx, menu 36; DeductionCompGroup.aspx, menu 38). The pages call SalaryComponentController (one Web API controller for
/// every page of the folder), which calls SalaryComponentManager -> SalaryComponentDB:
///   GetSalaryItemGroup  -> user_SelectSalaryCompGroup(@company_code)
///   CreateGroup         -> user_SalCompGroupInsertUpdateSingleItem (insert when the id is empty, else update by id; the company is the session's)
///   DeleteGroup         -> see <see cref="DeleteAsync"/>
/// </summary>
public class ComponentGroupService
{
    private readonly IConfiguration _config;
    public ComponentGroupService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>SalaryComponentDB.GetSalaryCompGroup: the rows of the company in the SP's order; no row = empty list (the legacy answered null).</summary>
    public async Task<List<ComponentGroupRow>> ListAsync(ComponentGroupKind kind, string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(kind.ListProcedure, conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ComponentGroupRow>();
        while (await r.ReadAsync(ct))
            list.Add(new ComponentGroupRow(r.IsDBNull(0) ? 0 : r.GetInt32(0), r.IsDBNull(2) ? "" : r.GetString(2), r.IsDBNull(3) ? "" : r.GetString(3)));
        return list;
    }

    /// <summary>True when the row <paramref name="id"/> belongs to the company (the legacy update did not look: it rewrote any id and moved the row to the caller's company).</summary>
    public async Task<bool> OwnsAsync(ComponentGroupKind kind, string domain, string companyCode, int id, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand($"SELECT COUNT(*) FROM {kind.GroupTable} WHERE id = @id AND company_code = @company", conn);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@company", companyCode);
        return (int)(await cmd.ExecuteScalarAsync(ct))! > 0;
    }

    /// <summary>
    /// SalaryComponentDB.CreateSalaryCompGroup: the SP with the id as an in/out parameter (null = new row). Nothing checks that the group id is unique (the legacy created a second row with the same group id)
    /// and an update may change the group id (the mapping rows keep the old one). Returns the id of the row.
    /// </summary>
    public async Task<int> SaveAsync(ComponentGroupKind kind, string domain, string companyCode, int id, string groupId, string groupName, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(kind.SaveProcedure, conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@group_id", groupId);
        cmd.Parameters.AddWithValue("@group_name", groupName);
        var idParam = cmd.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Direction = ParameterDirection.InputOutput, Value = id == 0 ? DBNull.Value : id });
        cmd.Parameters.Add(new SqlParameter("@ConcurrencyId", SqlDbType.Binary, 8) { Direction = ParameterDirection.InputOutput, Value = DBNull.Value });
        await cmd.ExecuteNonQueryAsync(ct);
        return idParam.Value is int i ? i : 0;
    }

    /// <summary>
    /// The Delete of a group page: SalaryComponentController.DeleteGroup (salary page) / DeleteDeductionGroup (deduction page). Both answered "1" whatever happened (the exception was caught and dropped);
    /// kept. LEGACY BUG #30 FIXED (owner, 2026-11-30): the legacy SALARY page called the DEDUCTION deletes, so the salary group stayed and a deduction group with the same group id disappeared; now each
    /// page deletes its own kind. The legacy SPs deleted by group id in every company of the database; here the deletes are limited to the caller's company (a security fix). One transaction.
    /// </summary>
    public async Task DeleteGroupAsync(ComponentGroupKind kind, string domain, string companyCode, string groupId, CancellationToken ct)
    {
        try { await DeleteAsync(kind, domain, companyCode, groupId, ct); }
        catch (SqlException) { /* the legacy caught it and still answered "1" */ }
    }

    /// <summary>Deletes the mapping rows and the group rows of the group id of one kind.</summary>
    public async Task DeleteAsync(ComponentGroupKind kind, string domain, string companyCode, string groupId, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        foreach (var table in new[] { kind.LogTable, kind.GroupTable })
        {
            await using var cmd = new SqlCommand($"DELETE FROM {table} WHERE group_id = @group_id AND company_code = @company", conn, tx);
            cmd.Parameters.AddWithValue("@group_id", groupId);
            cmd.Parameters.AddWithValue("@company", companyCode);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }
}
