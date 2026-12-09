using System.Text.RegularExpressions;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Services.UserManager;

public record AdminUserRow(
    Guid Id, string UserName, string? Email, string? Comment, DateTime? CreationDate, DateTime? LastLoginDate, DateTime? LastActivityDate,
    bool IsApproved, bool IsOnline, bool IsLockedOut, string? CompanyCode, string? EmployeeId);
public record AdminUserRoleInfo(string RoleName, int CompanyProfileId, string? CompanyCode);
public record AdminUserDetail(AdminUserRow User, DateTime? LastLockoutDate, DateTime? LastPasswordChangedDate, IReadOnlyList<AdminUserRoleInfo> Roles);
public record PagedResult<T>(int Total, int Page, int PageSize, IReadOnlyList<T> Items);
public record UserListFilter(bool? Approved = null, bool? Locked = null, bool? Online = null, string? CompanyCode = null, string? Role = null, string? Name = null);

/// <summary>A row of the invalid-credential report. The legacy report also showed the typed password; it is not part of this API.</summary>
public class InvalidCredentialRow
{
    public int Id { get; set; }
    public string UserName { get; set; } = "";
    public bool? IsApproved { get; set; }
    public bool? IsLockedOut { get; set; }
    public string? IpAddress { get; set; }
    public DateTime LoginAttemptDate { get; set; }
    public string? CompanyId { get; set; }
}

/// <summary>
/// The user pages of the legacy admin site (AdminPages: active_users, locked_users, online_users, users_by_company, users_by_role, add_user, edit_user,
/// InvalidCredentials), as one service. The legacy called Membership (stored procedures aspnet_Membership_GetAllUsers, UpdateUser, UnlockUser ...);
/// here the same data is the Identity table AspNetUsers. Every rule of the pages is kept; the differences are listed in docs/MIGRATION-STEPS.md.
/// </summary>
public class UserAdminService
{
    public const string UserNotFound = "The user could not be found.";
    public const string EmailExists = "That email already exists. Please select an different eamil id.";       // legacy text (add_user.aspx.cs, typo included)
    public const string UserExists = "User Name already exists.";
    public const string BadPasswordFormat = "Password format is not correct.";
    public const string BadEmployee = "Employee Credentials are not valid. Please provide valid Employee Credentials .";
    public const string NoCompany = "Add this company to list first.";
    public const string NeedCompanyOrEmployee = "Provide Company Code or Employee Code for member user.";
    public const string SelectRole = "Select a role.";
    public const string Created = "New Member Created Successfuly.";

    private static readonly Regex EditEmailPattern = new(@"^([\w\-\.]+)@((\[[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.)|(([\w\-]+\.)+))([a-zA-Z]{2,4}|[0-9]{1,3})(\]?)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex EditCommentPattern = new(@"^[a-zA-Z0-9_ .]*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The validators of edit_user.aspx (group EditUserGroup): the e-mail is required and must look like an address, the comment may hold letters, digits, space, dot and underscore only. null = fine.</summary>
    public static string? ValidateEdit(string? email, string? comment)
    {
        try
        {
            if (string.IsNullOrEmpty(email)) return "You must provide an email.";
            if (!EditEmailPattern.IsMatch(email)) return "Please provide valid email address.";
            if (!EditCommentPattern.IsMatch(comment ?? "")) return "Comment is not valid.";
            return null;
        }
        catch (RegexMatchTimeoutException) { return "Please provide valid email address."; }
    }

    // add_user.aspx.cs CheckPasswordFormate: the {8,15} is only a look-ahead without an end anchor, so it enforces 8+ characters and no maximum (kept)
    private static readonly Regex AddUserPasswordRule = new(@"^(?=.{8,15})(?=.*[a-z])(?=.*[A-Z])(?=.*[\d])(?=.*[\W]).*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex EmailRule = new(@"^([\w-\.]+)@((\[[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}\.)|(([\w-]+\.)+))([a-zA-Z]{2,4}|[0-9]{1,3})(\]?)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly IdpDbContext _ctx;
    private readonly IdentityUserManager _users;
    private readonly LegacySql _sql;
    private readonly ICompanyLookup _companies;
    private readonly IEmployeeDirectory _employees;
    private readonly TimeProvider _time;

    public UserAdminService(IdpDbContext ctx, IdentityUserManager users, LegacySql sql, ICompanyLookup companies, IEmployeeDirectory employees, TimeProvider time)
    { _ctx = ctx; _users = users; _sql = sql; _companies = companies; _employees = employees; _time = time; }

    private static bool Matches(Regex r, string text) { try { return r.IsMatch(text); } catch (RegexMatchTimeoutException) { return false; } }

    // ---- lists --------------------------------------------------------------------------------------------------------------------------------
    /// <summary>Membership.GetAllUsers + the page filters. Sorted by user name (the legacy procedure's order). "Online" = the user has a live refresh token.</summary>
    public async Task<PagedResult<AdminUserRow>> ListAsync(UserListFilter f, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(page, 1); pageSize = Math.Clamp(pageSize, 1, 200);
        var now = _time.GetUtcNow();
        var nowUtc = now.UtcDateTime;

        IQueryable<AppUser> q = _ctx.Users.AsNoTracking();
        if (f.Approved is { } approved) q = q.Where(u => u.IsApproved == approved);
        if (f.Locked is { } locked) q = locked ? q.Where(u => u.LockoutEnd != null && u.LockoutEnd > now) : q.Where(u => !(u.LockoutEnd != null && u.LockoutEnd > now));
        if (f.Online == true) q = q.Where(u => _ctx.RefreshTokens.Any(t => t.UserId == u.Id && t.RevokedAt == null && t.ExpiresAt > nowUtc));
        if (!string.IsNullOrWhiteSpace(f.CompanyCode)) { var company = f.CompanyCode; q = q.Where(u => u.CompanyId == company); }
        if (!string.IsNullOrWhiteSpace(f.Name)) { var pattern = $"%{f.Name.Trim()}%"; q = q.Where(u => EF.Functions.Like(u.UserName!, pattern)); }
        if (!string.IsNullOrWhiteSpace(f.Role))
        {
            var names = await _sql.GetUserNamesInRoleAsync(f.Role, ct);           // Roles.GetUsersInRole
            q = q.Where(u => names.Contains(u.UserName!));
        }

        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(u => u.UserName).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => new AdminUserRow(
                u.Id, u.UserName!, u.Email, u.Comment, u.CreateDate, u.LastLoginDate, u.LastActivityDate, u.IsApproved,
                _ctx.RefreshTokens.Any(t => t.UserId == u.Id && t.RevokedAt == null && t.ExpiresAt > nowUtc),
                u.LockoutEnd != null && u.LockoutEnd > now, u.CompanyId, u.EmployeeId))
            .ToListAsync(ct);
        return new PagedResult<AdminUserRow>(total, page, pageSize, items);
    }

    /// <summary>Roles.GetAllRoles.</summary>
    public async Task<List<string>> ListRolesAsync(CancellationToken ct = default) =>
        await _ctx.Roles.AsNoTracking().OrderBy(r => r.Name).Select(r => r.Name!).ToListAsync(ct);

    // ---- one user (edit_user.aspx) -------------------------------------------------------------------------------------------------------------
    public async Task<AdminUserDetail?> GetAsync(string userName, CancellationToken ct = default)
    {
        var user = await _users.FindByNameAsync(userName);
        if (user is null) return null;
        var nowUtc = _time.GetUtcNow().UtcDateTime;
        var online = await _ctx.RefreshTokens.AnyAsync(t => t.UserId == user.Id && t.RevokedAt == null && t.ExpiresAt > nowUtc, ct);
        var roles = (await _sql.GetUserRolesAsync(userName, ct)).Select(r => new AdminUserRoleInfo(r.RoleName, r.CompanyProfileId, r.CompanyCode)).ToList();
        var row = new AdminUserRow(user.Id, user.UserName!, user.Email, user.Comment, user.CreateDate, user.LastLoginDate, user.LastActivityDate, user.IsApproved, online,
            LockoutPolicy.IsLocked(user), user.CompanyId, user.EmployeeId);
        return new AdminUserDetail(row, user.LastLockoutDate, user.LastPasswordChangedDate, roles);
    }

    /// <summary>
    /// edit_user.aspx UserInfo_ItemUpdating: IsApproved is always taken; the e-mail and the comment only when they are not empty. (The legacy also sets the
    /// user's LastLoginDate / LastActivityDate to today on every admin edit — kept, same as the legacy.)
    /// </summary>
    public async Task<OpResult> UpdateAsync(string userName, bool isApproved, string? email, string? comment, CancellationToken ct = default)
    {
        var user = await _users.FindByNameAsync(userName);
        if (user is null) return new OpResult(false, UserNotFound);

        if (!string.IsNullOrEmpty(email))
        {
            if (!Matches(EmailRule, email)) return new OpResult(false, "Please provide valid email address.");
            var normalized = _users.NormalizeEmail(email);
            if (await _ctx.Users.AsNoTracking().AnyAsync(u => u.NormalizedEmail == normalized && u.Id != user.Id, ct)) return new OpResult(false, EmailExists);
            user.Email = email;
        }
        if (!string.IsNullOrEmpty(comment)) user.Comment = comment;
        user.IsApproved = isApproved;
        user.LastLoginDate = _time.GetLocalNow().DateTime.Date;           // legacy CustomMembershipProvider.UpdateUser: LastLoginDate = LastActivityDate = DateTime.Now.Date
        user.LastActivityDate = _time.GetLocalNow().DateTime.Date;

        var res = await _users.UpdateAsync(user);
        return res.Succeeded ? new OpResult(true) : new OpResult(false, string.Join("; ", res.Errors.Select(e => e.Description)));
    }

    /// <summary>aspnet_Membership_UnlockUser: not locked, counter 0, no window, no last-lockout date.</summary>
    public async Task<OpResult> UnlockAsync(string userName, CancellationToken ct = default)
    {
        var user = await _users.FindByNameAsync(userName);
        if (user is null) return new OpResult(false, UserNotFound);
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        user.FailedPasswordAttemptWindowStart = null;
        user.LastLockoutDate = null;
        var res = await _users.UpdateAsync(user);
        return res.Succeeded ? new OpResult(true) : new OpResult(false, string.Join("; ", res.Errors.Select(e => e.Description)));
    }

    /// <summary>edit_user.aspx Button2_Click: UserManager.DeleteUserDetails + Membership.DeleteUser(user, true) = the user and its member role links (AspNetUserRoles, by cascade) and related rows. The desktop table UserInRoles (admin role per company) is NOT touched: Membership.DeleteUser never deleted it.</summary>
    public async Task<OpResult> DeleteAsync(string userName, CancellationToken ct = default)
    {
        var user = await _users.FindByNameAsync(userName);
        if (user is null) return new OpResult(false, UserNotFound);

        await using var tx = await _ctx.Database.BeginTransactionAsync(ct);
        await _ctx.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.PasswordLog WHERE UserId = {user.Id}", ct);      // FK to AspNetUsers
        var res = await _users.DeleteAsync(user);                                                                               // tokens / OTP challenges cascade
        if (!res.Succeeded) return new OpResult(false, string.Join("; ", res.Errors.Select(e => e.Description)));
        await tx.CommitAsync(ct);
        return new OpResult(true);
    }

    // ---- add a member (add_user.aspx) ------------------------------------------------------------------------------------------------------------
    public async Task<OpResult> AddMemberAsync(string role, string userName, string password, string email, string? companyCode, string? employeeCode, bool isApproved, CancellationToken ct = default)
    {
        if (role != "member") return new OpResult(false, SelectRole);                    // the legacy page offers only the role "member" and does nothing else
        companyCode ??= ""; employeeCode ??= "";
        if (companyCode == "" && employeeCode == "") return new OpResult(false, NeedCompanyOrEmployee);

        var company = await _companies.GetCompanyAsync(companyCode, ct);
        if (company is null) return new OpResult(false, NoCompany);
        if (await _users.FindByNameAsync(userName) is not null) return new OpResult(false, UserExists);
        if (!Matches(AddUserPasswordRule, password)) return new OpResult(false, BadPasswordFormat);
        if (!await _employees.CheckRegistrationCredentialsAsync(company.Value.Domain, companyCode, employeeCode, email, ct)) return new OpResult(false, BadEmployee);
        var normalized = _users.NormalizeEmail(email);
        if (await _ctx.Users.AsNoTracking().AnyAsync(u => u.NormalizedEmail == normalized, ct)) return new OpResult(false, EmailExists);

        var now = _time.GetLocalNow().DateTime;
        var user = new AppUser { UserName = userName, Email = email, IsApproved = isApproved, CompanyId = companyCode, EmployeeId = employeeCode, CreateDate = now, LastPasswordChangedDate = now };
        var res = await _users.CreateAsync(user, password);
        return res.Succeeded ? new OpResult(true) : new OpResult(false, string.Join("; ", res.Errors.Select(e => e.Description)));
    }

    // ---- invalid credential report (InvalidCredentials.aspx) -----------------------------------------------------------------------------------
    /// <summary>
    /// GetInvalidCredentialLogs: failed logins of member users (users with a company / employee). The legacy built its WHERE clause by joining the typed
    /// text into SQL; here every filter is a parameter. Default order: newest first.
    /// </summary>
    public async Task<PagedResult<InvalidCredentialRow>> InvalidCredentialsAsync(string? userName, DateTime? from, DateTime? to, string? sort, bool descending, int page, int pageSize, CancellationToken ct = default, string? companyCode = null)
    {
        page = Math.Max(page, 1); pageSize = Math.Clamp(pageSize, 1, 200);
        IQueryable<InvalidCredentialRow> q = _ctx.Database.SqlQuery<InvalidCredentialRow>($"""
            SELECT l.InvalidCredentialsLogID AS Id, l.UserName, l.IsApproved, l.IsLockedOut, l.IPAddress AS IpAddress, l.LoginAttemptDate, u.CompanyId
            FROM dbo.InvalidCredentialsLog l
            JOIN dbo.AspNetUsers u ON u.UserName = l.UserName
            WHERE u.CompanyId IS NOT NULL OR u.EmployeeId IS NOT NULL
            """);

        if (!string.IsNullOrEmpty(companyCode)) q = q.Where(r => r.CompanyId == companyCode);      // legacy: CompanyId = the admin's company
        if (!string.IsNullOrWhiteSpace(userName)) { var pattern = $"%{userName.Trim()}%"; q = q.Where(r => EF.Functions.Like(r.UserName, pattern)); }
        if (from is { } f) q = q.Where(r => r.LoginAttemptDate >= f);          // legacy: LoginAttemptDate BETWEEN from AND to, both as typed (a date = its midnight)
        if (to is { } t) q = q.Where(r => r.LoginAttemptDate <= t);

        var total = await q.CountAsync(ct);
        q = (sort ?? "LoginAttemptDate") switch
        {
            "UserName" => descending ? q.OrderByDescending(r => r.UserName) : q.OrderBy(r => r.UserName),
            "IsApproved" => descending ? q.OrderByDescending(r => r.IsApproved) : q.OrderBy(r => r.IsApproved),
            "IsLockedOut" => descending ? q.OrderByDescending(r => r.IsLockedOut) : q.OrderBy(r => r.IsLockedOut),
            "IpAddress" => descending ? q.OrderByDescending(r => r.IpAddress) : q.OrderBy(r => r.IpAddress),
            _ => descending ? q.OrderByDescending(r => r.LoginAttemptDate) : q.OrderBy(r => r.LoginAttemptDate)
        };
        var items = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<InvalidCredentialRow>(total, page, pageSize, items);
    }
}
