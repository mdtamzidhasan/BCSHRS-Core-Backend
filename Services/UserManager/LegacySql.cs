using System.Data;
using BCSHRS.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BCSHRS.Services.UserManager;

public record ResetRequest(int Id, Guid UserId, string? UserName, Guid SessionId, DateTime RequestDate, bool IsUsed, int MinuteDiff);
public record PasswordLogRow(int Id, string? Password, string? Salt, DateTime? ChangeDate);
public record UserRoleRow(Guid RoleId, string UserName, int CompanyProfileId, string RoleName, string? CompanyCode);
public record RoleMenuRow(int MenuId, bool Active, bool CanCreate, bool CanUpdate, bool CanDelete, string? MenuName, string? MenuLocation);

public interface ICompanyLookup
{
    Task<(int Id, string Domain)?> GetCompanyAsync(string companyCode, CancellationToken ct = default);
}

/// <summary>
/// The legacy stored procedures that now live in BCSHRS_idp, called with plain ADO.NET (as the legacy DAL did).
/// It runs on the connection (and the current transaction) of the EF context, so a password change, a reset request and the
/// user update can be one transaction.
/// </summary>
public class LegacySql : ICompanyLookup
{
    private readonly IdpDbContext _ctx;
    public LegacySql(IdpDbContext ctx) => _ctx = ctx;

    private async Task<T> RunAsync<T>(string text, CommandType type, Action<SqlCommand> prepare, Func<SqlCommand, Task<T>> execute, CancellationToken ct)
    {
        var conn = (SqlConnection)_ctx.Database.GetDbConnection();
        var closed = conn.State != ConnectionState.Open;
        if (closed) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = text;
            cmd.CommandType = type;
            if (_ctx.Database.CurrentTransaction?.GetDbTransaction() is SqlTransaction tx) cmd.Transaction = tx;
            prepare(cmd);
            return await execute(cmd);
        }
        finally { if (closed) await conn.CloseAsync(); }
    }

    private static object Db(object? v) => v ?? DBNull.Value;
    private static string? Str(SqlDataReader r, string col) { var o = r.GetOrdinal(col); return r.IsDBNull(o) ? null : r.GetString(o); }

    // ---- forgot-password / expired-password requests (aspnet_Users_Password_Reset) ---------------------------------------------
    public Task<ResetRequest?> GetResetRequestAsync(Guid sessionId, CancellationToken ct = default) =>
        RunAsync("SelectPasswordResetRequest", CommandType.StoredProcedure,
            c => c.Parameters.AddWithValue("@SessionId", sessionId),
            async c =>
            {
                await using var r = await c.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return null;
                return new ResetRequest(r.GetInt32(r.GetOrdinal("id")), r.GetGuid(r.GetOrdinal("UserId")), Str(r, "UserName"), r.GetGuid(r.GetOrdinal("SessionId")),
                    r.GetDateTime(r.GetOrdinal("ResetRequetDate")), r.GetBoolean(r.GetOrdinal("IsUsed")), r.GetInt32(r.GetOrdinal("MinuteDiff")));
            }, ct);

    /// <summary>User_InsertUpdatePasswordResetRequest. id == null: new request; otherwise IsUsed of that row is updated. Returns the row id.</summary>
    public Task<int> SaveResetRequestAsync(int? id, string applicationName, string userName, Guid sessionId, bool isUsed, CancellationToken ct = default) =>
        RunAsync("User_InsertUpdatePasswordResetRequest", CommandType.StoredProcedure,
            c =>
            {
                c.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Direction = ParameterDirection.InputOutput, Value = Db(id) });
                c.Parameters.AddWithValue("@ApplicationName", applicationName);
                c.Parameters.AddWithValue("@UserName", userName);
                c.Parameters.AddWithValue("@SessionId", sessionId);
                c.Parameters.AddWithValue("@IsUsed", isUsed);
                c.Parameters.Add(new SqlParameter("@concurrencyId", SqlDbType.Timestamp) { Direction = ParameterDirection.Output });
            },
            async c => { await c.ExecuteNonQueryAsync(ct); return (int)c.Parameters["@id"].Value; }, ct);

    // ---- failed-login log (InvalidCredentialsLog): the typed password is NOT written (the legacy code stored it in clear text) ----
    public Task LogInvalidCredentialAsync(string applicationName, string userName, string? ip, CancellationToken ct = default) =>
        RunAsync<int>("InvalidCredentialsLog_Insert", CommandType.StoredProcedure,
            c =>
            {
                c.Parameters.AddWithValue("@ApplicationName", applicationName);
                c.Parameters.AddWithValue("@UserName", userName.Length > 256 ? userName[..256] : userName);
                c.Parameters.AddWithValue("@Password", DBNull.Value);
                c.Parameters.AddWithValue("@IPAddress", Db(ip is null ? null : (ip.Length > 15 ? ip[..15] : ip)));   // column is varchar(15)
            },
            async c => await c.ExecuteNonQueryAsync(ct), ct);

    // ---- password history (PasswordLog) ----------------------------------------------------------------------------------------------
    public Task<List<PasswordLogRow>> GetPasswordLogsAsync(Guid userId, CancellationToken ct = default) =>
        RunAsync("GetPasswordChangeLogs", CommandType.StoredProcedure,
            c => c.Parameters.AddWithValue("@UserId", userId),
            async c =>
            {
                var list = new List<PasswordLogRow>();
                await using var r = await c.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    list.Add(new PasswordLogRow(r.GetInt32(r.GetOrdinal("Id")), Str(r, "Password"), Str(r, "PasswordSalt"),
                        r.IsDBNull(r.GetOrdinal("ChangeDate")) ? null : r.GetDateTime(r.GetOrdinal("ChangeDate"))));
                return list;
            }, ct);

    /// <summary>
    /// Adds a history row. Done with INSERT, not User_InsertUpdatePasswordLog: that procedure has a 100-character @passw parameter,
    /// too short for an ASP.NET Core Identity hash (the column itself is nvarchar(128)). New rows have no salt (the hash carries it).
    /// </summary>
    public Task AddPasswordLogAsync(Guid userId, string hash, string? salt, CancellationToken ct = default) =>
        RunAsync<int>("INSERT INTO dbo.PasswordLog (UserId, Password, PasswordSalt, ChangeDate) VALUES (@u, @p, @s, GETDATE())", CommandType.Text,
            c =>
            {
                c.Parameters.AddWithValue("@u", userId);
                c.Parameters.AddWithValue("@p", hash);
                c.Parameters.AddWithValue("@s", Db(salt));
            },
            async c => await c.ExecuteNonQueryAsync(ct), ct);

    // ---- company / roles / permissions ------------------------------------------------------------------------------------------------
    /// <summary>The "domain" (= connection name BCSHRS1..4) of a company, as GetUserDetials chose it: CompanyProfile.type where module = 'BCSHRS'.</summary>
    public Task<(int Id, string Domain)?> GetCompanyAsync(string companyCode, CancellationToken ct = default) =>
        RunAsync<(int, string)?>("SELECT TOP 1 id, type FROM dbo.CompanyProfile WHERE company_code = @c AND module = 'BCSHRS' ORDER BY id", CommandType.Text,
            c => c.Parameters.AddWithValue("@c", companyCode),
            async c =>
            {
                await using var r = await c.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct) || r.IsDBNull(1)) return null;
                return (r.GetInt32(0), r.GetString(1));
            }, ct);

    /// <summary>SelectUserRoles: the company-wise roles of a user name (UserInRoles).</summary>
    public Task<List<UserRoleRow>> GetUserRolesAsync(string userName, CancellationToken ct = default) =>
        RunAsync("SelectUserRoles", CommandType.StoredProcedure,
            c => c.Parameters.AddWithValue("@userName", userName.Length > 50 ? userName[..50] : userName),
            async c =>
            {
                var list = new List<UserRoleRow>();
                await using var r = await c.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    list.Add(new UserRoleRow(r.GetGuid(r.GetOrdinal("RoleId")), r.GetString(r.GetOrdinal("UserName")), r.GetInt32(r.GetOrdinal("CompanyProfileId")),
                        r.GetString(r.GetOrdinal("RoleName")), Str(r, "CompanyCode")));
                return list;
            }, ct);

    /// <summary>SelectAllUserRoleWithCompany(@company_code) (RoleManager.GetAllUserRoles(companyCode)): every user-in-role row of the company, one row per role (a user with two roles appears twice).</summary>
    public Task<List<UserRoleRow>> GetCompanyUserRolesAsync(string companyCode, CancellationToken ct = default) =>
        RunAsync("SelectAllUserRoleWithCompany", CommandType.StoredProcedure,
            c => c.Parameters.AddWithValue("@company_code", companyCode),
            async c =>
            {
                var list = new List<UserRoleRow>();
                await using var r = await c.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    list.Add(new UserRoleRow(r.GetGuid(r.GetOrdinal("RoleId")), r.GetString(r.GetOrdinal("UserName")), r.GetInt32(r.GetOrdinal("CompanyProfileId")), r.GetString(r.GetOrdinal("RoleName")), Str(r, "CompanyCode")));
                return list;
            }, ct);

    /// <summary>User_InsertUpdateUserComment (UserManager.SaveUserComment): a new row of UserRemarks (employee, company, name, the account's e-mail, the phone number the person typed, the comment).</summary>
    public Task SaveUserCommentAsync(string employeeId, string companyCode, string employeeName, string email, string phone, string remarks, CancellationToken ct = default) =>
        RunAsync<int>("User_InsertUpdateUserComment", CommandType.StoredProcedure,
            c =>
            {
                c.Parameters.Add(new SqlParameter("@id", SqlDbType.Int) { Direction = ParameterDirection.InputOutput, Value = DBNull.Value });
                c.Parameters.AddWithValue("@employee_id", employeeId);
                c.Parameters.AddWithValue("@company_code", companyCode);
                c.Parameters.AddWithValue("@employee_name", employeeName);
                c.Parameters.AddWithValue("@email", email);
                c.Parameters.AddWithValue("@phone_number", phone);
                c.Parameters.AddWithValue("@remarks", remarks);
                c.Parameters.Add(new SqlParameter("@concurrencyId", SqlDbType.Binary, 8) { Direction = ParameterDirection.InputOutput, Value = DBNull.Value });
            },
            async c => await c.ExecuteNonQueryAsync(ct), ct);

    /// <summary>SelectRoleWebMenus: the menu permissions of a role (tbl_RoleWebMenu).</summary>
    public Task<List<RoleMenuRow>> GetRoleMenusAsync(Guid roleId, CancellationToken ct = default) =>
        RunAsync("SelectRoleWebMenus", CommandType.StoredProcedure,
            c => c.Parameters.AddWithValue("@roleId", roleId),
            async c =>
            {
                var list = new List<RoleMenuRow>();
                await using var r = await c.ExecuteReaderAsync(ct);
                bool B(string col) { var o = r.GetOrdinal(col); return !r.IsDBNull(o) && r.GetBoolean(o); }
                while (await r.ReadAsync(ct))
                    list.Add(new RoleMenuRow(r.GetInt32(r.GetOrdinal("MenuId")), B("Active"), B("CanCreate"), B("CanUpdate"), B("CanDelete"), Str(r, "MenuName"), Str(r, "MenuLocation")));
                return list;
            }, ct);

    // ---- admin user pages ---------------------------------------------------------------------------------------------------------------
    /// <summary>Roles.GetUsersInRole(role): the user names that have a role of this name in any company.</summary>
    public Task<List<string>> GetUserNamesInRoleAsync(string roleName, CancellationToken ct = default) =>
        RunAsync("SELECT DISTINCT r.UserName FROM dbo.UserInRoles r JOIN dbo.AspNetRoles ar ON ar.Id = r.RoleId WHERE ar.Name = @n", CommandType.Text,
            c => c.Parameters.AddWithValue("@n", roleName),
            async c =>
            {
                var list = new List<string>();
                await using var r = await c.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
                return list;
            }, ct);

    /// <summary>All UserInRoles rows (desktop admin role per company) of a user name. NOT used by the member-user delete any more (it was wrong: legacy Membership.DeleteUser does not touch this table).</summary>
    public Task<int> DeleteUserInRolesAsync(string userName, CancellationToken ct = default) =>
        RunAsync("DELETE FROM dbo.UserInRoles WHERE UserName = @u", CommandType.Text,
            c => c.Parameters.AddWithValue("@u", userName),
            async c => await c.ExecuteNonQueryAsync(ct), ct);
}
