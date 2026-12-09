using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Controllers.AdminPages;

public class UserRoleRowDto { public int UserRoleId { get; set; } public string? UserName { get; set; } public Guid RoleId { get; set; } public string? RoleName { get; set; } public int CompanyProfileId { get; set; } public string? CompanyName { get; set; } public string? CompanyCode { get; set; } }
public class WebEventRowDto { public int WebEventId { get; set; } public string? FormName { get; set; } public string? ActionName { get; set; } public string? Description { get; set; } }
public class RoleEventFlagsDto { public int WebEventId { get; set; } public bool CanRead { get; set; } public bool CanCreate { get; set; } public bool CanUpdate { get; set; } public bool CanDelete { get; set; } }

public record UpdateUserRequest([StringLength(256)] string? Email, [StringLength(255)] string? Comment, bool IsApproved);
public record AssignRoleRequest(int? Id, [Required] string UserName, [Required] Guid RoleId, [Required] int CompanyId);
public record WebEventRequest(int? Id, [Required, StringLength(100)] string FormName, [StringLength(100)] string? ActionName, [StringLength(100)] string? Description);
public record RoleEventItem(int WebEventId, bool CanRead, bool CanCreate, bool CanUpdate, bool CanDelete);
public record SaveRoleEventsRequest([Required] Guid RoleId, List<RoleEventItem>? Reports);

/// <summary>
/// Admin user management for the React admin area: member users (list / edit / unlock / delete, by role / by company), the user-role
/// assignment (UserInRoles for the desktop admins), Web Events and Role Web Reports. Same gate as AdminAccessController.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminUsersController : ControllerBase, IActionFilter
{
    /// <summary>LEGACY: the salary Creator / Reviewer / Approver events a role may hold only one of.</summary>
    private static readonly int[] SalaryCreationEvents = [24, 25, 26];

    private readonly IdpDbContext _db;
    private readonly UserManager<AppUser> _users;
    private readonly IDesktopDirectory _desktop;
    private readonly PermissionService _permissions;
    private readonly UserAdminService _admin;

    public AdminUsersController(IdpDbContext db, UserManager<AppUser> users, IDesktopDirectory desktop, PermissionService permissions, UserAdminService admin)
    { _db = db; _users = users; _desktop = desktop; _permissions = permissions; _admin = admin; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private static IActionResult Msg(string message) => new BadRequestObjectResult(new { message });

    private async Task<bool> HasMenuAsync(int menuId, CancellationToken ct) =>
        User.FindFirstValue("name") is { } name && int.TryParse(User.FindFirstValue("companyProfileId"), out var company) && await _permissions.HasAsync(name, company, menuId, Operation.Read, ct);

    // ---- member users (menus 14 / 15 / 21) -----------------------------------------------------------------------------------------------------
    public record UserListQuery(string? Search, string? Status, string? Locked, string? Online, string? Role, string? Sort, int Page = 1, int PageSize = 20, string? Letter = null);

    /// <summary>Add User grid (menu 15): search by user name / employee id, filters active / locked / online / role, sort.</summary>
    [HttpGet("users"), HasPermission(WebEventValue.AddUser, Operation.Read)]
    public Task<IActionResult> Users([FromQuery] UserListQuery q, CancellationToken ct) => ListAsync(q, null, ct);

    /// <summary>users_by_role.aspx (menu 14): every user, optionally narrowed to one role.</summary>
    [HttpGet("users/by-role"), HasPermission(WebEventValue.Users, Operation.Read)]
    public Task<IActionResult> UsersByRole([FromQuery] UserListQuery q, CancellationToken ct) => ListAsync(q, null, ct);

    /// <summary>users_by_company.aspx (menu 21): the users of the admin's own company.</summary>
    [HttpGet("users/by-company"), HasPermission(WebEventValue.UsersByCompany, Operation.Read)]
    public Task<IActionResult> UsersByCompany([FromQuery] UserListQuery q, CancellationToken ct) => ListAsync(q, User.FindFirstValue("companyCode"), ct);

    // ---- the four legacy list pages (menus 16 / 18 / 19 / 20) -----------------------------------------------------------------------------------
    // Legacy: users.aspx (menus 14 "User Lists" and 16 "Users by Name": A - Z links), active_users.aspx (a drop-down Active / Inactive), online_users.aspx (only the online users) and locked_users.aspx
    // (only the locked out users), all over Membership.GetAllUsers (every company), with the columns User Name, Email, Comments, Creation Date, Last Login Date, Last Activity Date, Is Active, Is Online,
    // Is Locked Out. The paging is new (9,000 users); every page has its own menu check as in the legacy.

    /// <summary>users.aspx: "All" or one letter A - Z = the users whose name starts with it (Membership.FindUsersByName(letter + "%")). Menu 14 or 16.</summary>
    [HttpGet("users/by-name")]
    public async Task<IActionResult> UsersByName([FromQuery] string? letter, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        if (!await HasMenuAsync(WebEventValue.Users, ct) && !await HasMenuAsync(WebEventValue.UsersByName, ct)) return Forbid();
        letter = string.IsNullOrWhiteSpace(letter) ? "All" : letter.Trim();
        if (letter != "All" && !(letter.Length == 1 && char.IsAsciiLetterUpper(letter[0]))) return Msg("The letter must be All or one of A - Z.");
        return await ListAsync(new UserListQuery(null, null, null, null, null, null, page, pageSize, letter == "All" ? null : letter), null, ct);
    }

    /// <summary>active_users.aspx: status = active (the default) or inactive. LEGACY QUIRK KEPT: the page checks the menu "Add User" (15), not "Active Users" (18).</summary>
    [HttpGet("users/active"), HasPermission(WebEventValue.AddUser, Operation.Read)]
    public Task<IActionResult> ActiveUsers([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        status is null or "active" or "inactive"
            ? ListAsync(new UserListQuery(null, status ?? "active", null, null, null, null, page, pageSize), null, ct)
            : Task.FromResult(Msg("The status must be active or inactive."));

    /// <summary>online_users.aspx: the users that are online now. Menu 19.</summary>
    [HttpGet("users/online"), HasPermission(WebEventValue.OnlienUsers, Operation.Read)]
    public Task<IActionResult> OnlineUsers([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        ListAsync(new UserListQuery(null, null, null, "1", null, null, page, pageSize), null, ct);

    /// <summary>locked_users.aspx: the users that are locked out now. Menu 20.</summary>
    [HttpGet("users/locked"), HasPermission(WebEventValue.LockOutUsers, Operation.Read)]
    public Task<IActionResult> LockedUsers([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        ListAsync(new UserListQuery(null, null, "1", null, null, null, page, pageSize), null, ct);

    private async Task<IActionResult> ListAsync(UserListQuery q, string? companyCode, CancellationToken ct)
    {
        var query = _db.Users.AsNoTracking().AsQueryable();
        var nowUtc = DateTime.UtcNow;
        var now = DateTimeOffset.UtcNow;

        // legacy: locked users and online users are separate pages with their own menu (20 / 19); the combined grid must not open them to a role that lacks the menu
        if (q.Locked is "0" or "1" && !await HasMenuAsync(WebEventValue.LockOutUsers, ct)) return Forbid();
        if (q.Online is "0" or "1" && !await HasMenuAsync(WebEventValue.OnlienUsers, ct)) return Forbid();

        if (companyCode is not null) query = query.Where(u => u.CompanyId == companyCode);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            query = query.Where(u => u.UserName!.Contains(s) || (u.EmployeeId != null && u.EmployeeId.Contains(s)));
        }
        if (!string.IsNullOrEmpty(q.Letter)) { var l = q.Letter; query = query.Where(u => u.UserName!.StartsWith(l)); }
        if (q.Status is "active" or "inactive") { var a = q.Status == "active"; query = query.Where(u => u.IsApproved == a); }
        if (q.Locked is "0" or "1") { var l = q.Locked == "1"; query = query.Where(u => (u.LockoutEnd != null && u.LockoutEnd > now) == l); }
        if (q.Online is "0" or "1") { var o = q.Online == "1"; query = query.Where(u => _db.RefreshTokens.Any(t => t.UserId == u.Id && t.RevokedAt == null && t.ExpiresAt > nowUtc) == o); }
        if (!string.IsNullOrWhiteSpace(q.Role))
        {
            var role = q.Role.Trim().ToUpper();
            query = query.Where(u => _db.UserRoles.Any(ur => ur.UserId == u.Id && _db.Roles.Any(r => r.Id == ur.RoleId && r.NormalizedName == role)));
        }

        query = q.Sort switch
        {
            "online" => query.OrderByDescending(u => _db.RefreshTokens.Any(t => t.UserId == u.Id && t.RevokedAt == null && t.ExpiresAt > nowUtc)).ThenBy(u => u.UserName),
            "approved" => query.OrderByDescending(u => u.IsApproved).ThenBy(u => u.UserName),
            "locked" => query.OrderByDescending(u => u.LockoutEnd != null && u.LockoutEnd > now).ThenBy(u => u.UserName),
            _ => query.OrderBy(u => u.UserName),
        };

        var pageSize = Math.Clamp(q.PageSize, 1, 200);
        var page = Math.Max(1, q.Page);
        var total = await query.CountAsync(ct);
        var rows = await query.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => new
            {
                id = u.Id, userName = u.UserName, email = u.Email, comment = u.Comment, employeeId = u.EmployeeId, companyId = u.CompanyId,
                createDate = u.CreateDate, lastLoginDate = u.LastLoginDate, lastActivityDate = u.LastActivityDate, isApproved = u.IsApproved,
                isLockedOut = u.LockoutEnd != null && u.LockoutEnd > now,
                isOnline = _db.RefreshTokens.Any(t => t.UserId == u.Id && t.RevokedAt == null && t.ExpiresAt > nowUtc),
                roles = _db.UserRoles.Where(ur => ur.UserId == u.Id).Join(_db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name).ToList(),
            }).ToListAsync(ct);

        return Ok(new { total, page, pageSize, roles = await _db.Roles.OrderBy(r => r.Name).Select(r => r.Name).ToListAsync(ct), users = rows });
    }

    [HttpGet("users/{id:guid}"), HasPermission(WebEventValue.AddUser, Operation.Read)]
    public async Task<IActionResult> GetUser(Guid id, CancellationToken ct)
    {
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return NotFound(new { message = "User not found." });
        var roles = await _db.UserRoles.Where(ur => ur.UserId == id).Join(_db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name).ToListAsync(ct);
        return Ok(new
        {
            id = u.Id, userName = u.UserName, email = u.Email, comment = u.Comment, employeeId = u.EmployeeId, companyId = u.CompanyId,
            isApproved = u.IsApproved, isLockedOut = LockoutPolicy.IsLocked(u), createDate = u.CreateDate, lastLoginDate = u.LastLoginDate,
            lastActivityDate = u.LastActivityDate, lastPasswordChangedDate = u.LastPasswordChangedDate, roles,
        });
    }

    /// <summary>LEGACY edit_user.aspx: only e-mail, comment and the approval flag are editable.</summary>
    [HttpPut("users/{id:guid}"), HasPermission(WebEventValue.AddUser, Operation.Update), HasPermission(WebEventValue.AddUser, Operation.Read)]       // legacy: Active flag too
    public async Task<IActionResult> UpdateUser(Guid id, UpdateUserRequest r, CancellationToken ct)
    {
        if (UserAdminService.ValidateEdit(r.Email?.Trim(), r.Comment) is { } invalid) return Msg(invalid);       // the page's validators
        var u = await _users.FindByIdAsync(id.ToString());
        if (u is null) return NotFound(new { message = "User not found." });
        var res = await _admin.UpdateAsync(u.UserName!, r.IsApproved, r.Email?.Trim(), r.Comment, ct);
        return res.Ok ? Ok(new { message = "Update Successful." }) : Msg("Update Failed: " + res.Error);       // legacy UserUpdateMessage texts
    }

    /// <summary>LEGACY aspnet_Membership_UnlockUser: lock, failed-attempt counter and window are cleared.</summary>
    [HttpPost("users/{id:guid}/unlock"), HasPermission(WebEventValue.AddUser, Operation.Update), HasPermission(WebEventValue.AddUser, Operation.Read)]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct)
    {
        var u = await _users.FindByIdAsync(id.ToString());
        if (u is null) return Msg("Can't unlock user.");
        var res = await _admin.UnlockAsync(u.UserName!, ct);
        return res.Ok ? Ok(new { message = "User unlocked." }) : Msg(res.Error!);
    }

    [HttpDelete("users/{id:guid}"), HasPermission(WebEventValue.AddUser, Operation.Delete), HasPermission(WebEventValue.AddUser, Operation.Read)]
    public async Task<IActionResult> DeleteUser(Guid id, CancellationToken ct)
    {
        var u = await _users.FindByIdAsync(id.ToString());
        if (u is null) return NotFound(new { message = "User not found." });
        var res = await _admin.DeleteAsync(u.UserName!, ct);
        return res.Ok ? Ok(new { message = "User deleted successfully." }) : Msg(res.Error!);
    }

    // ---- user role assignment (menu 5) ---------------------------------------------------------------------------------------------------------
    [HttpGet("user-role-assignment"), HasPermission(WebEventValue.UserRoles, Operation.Read)]
    public async Task<IActionResult> Assignments(CancellationToken ct) => Ok(new
    {
        assignments = await _db.Database.SqlQueryRaw<UserRoleRowDto>(
            @"SELECT u.UserRoleId, u.UserName, u.RoleId, r.Name AS RoleName, u.CompanyProfileId, c.cname AS CompanyName, c.company_code AS CompanyCode
              FROM dbo.UserInRoles u JOIN dbo.AspNetRoles r ON r.Id = u.RoleId JOIN dbo.CompanyProfile c ON c.id = u.CompanyProfileId ORDER BY u.UserName").ToListAsync(ct),
        roles = await _db.Roles.OrderBy(r => r.Name).Select(r => new { id = r.Id, name = r.Name }).ToListAsync(ct),
        users = (await _desktop.ListUsersAsync(ct)).Select(x => new { userName = x.UserName, fullName = x.FullName }),
        companies = await _db.Database.SqlQueryRaw<CompanyRowDto>("SELECT id AS Id, company_code AS CompanyCode, cname AS Cname, type AS Type FROM dbo.CompanyProfile ORDER BY cname").ToListAsync(ct),
    });

    /// <summary>LEGACY UserController.Post (Create or Update flag) + UserManager.CreateUserInRole: no role for a BCSHRS4 company. One role per (user, company): an existing pair is updated.</summary>
    [HttpPost("user-role-assignment"), HasPermission(WebEventValue.UserRoles, Operation.Save)]
    public async Task<IActionResult> Assign(AssignRoleRequest r, CancellationToken ct)
    {
        var company = (await _db.Database.SqlQueryRaw<CompanyRowDto>("SELECT id AS Id, company_code AS CompanyCode, cname AS Cname, type AS Type FROM dbo.CompanyProfile WHERE id = {0}", r.CompanyId).ToListAsync(ct)).FirstOrDefault();
        if (company is null) return Msg("Company not found.");
        if (company.Type == "BCSHRS4") return Msg("Role assignment is not permitted for this company.");
        if (!await _db.Roles.AnyAsync(x => x.Id == r.RoleId, ct)) return Msg("Role not found.");
        if (!(await _desktop.ListUsersAsync(ct)).Any(x => x.UserName == r.UserName)) return Msg("User not found.");

        var existingId = r.Id ?? (await _db.Database.SqlQueryRaw<int>("SELECT UserRoleId AS Value FROM dbo.UserInRoles WHERE UserName = {0} AND CompanyProfileId = {1}", r.UserName, r.CompanyId).ToListAsync(ct)).Select(x => (int?)x).FirstOrDefault();
        try
        {
            if (existingId is null)
                await _db.Database.ExecuteSqlRawAsync("INSERT INTO dbo.UserInRoles (UserName, RoleId, CompanyProfileId, Module, Domain) VALUES ({0}, {1}, {2}, 'BCSHRS', {3})", [r.UserName, r.RoleId, r.CompanyId, company.Type ?? ""], ct);
            else
                await _db.Database.ExecuteSqlRawAsync("UPDATE dbo.UserInRoles SET UserName = {0}, RoleId = {1}, CompanyProfileId = {2}, Module = 'BCSHRS' WHERE UserRoleId = {3}", [r.UserName, r.RoleId, r.CompanyId, existingId], ct);
        }
        catch (DbUpdateException) { return Msg("This user already has a role in that company."); }   // uc_Person unique key
        _permissions.Invalidate(r.RoleId);
        return Ok(new { message = "Successful." });
    }

    [HttpDelete("user-role-assignment/{id:int}"), HasPermission(WebEventValue.UserRoles, Operation.Delete)]
    public async Task<IActionResult> Unassign(int id, CancellationToken ct)
    {
        await _db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.UserInRoles WHERE UserRoleId = {0}", [id], ct);
        return Ok(new { message = "Successful." });
    }

    // ---- web events (menu 6) -------------------------------------------------------------------------------------------------------------------
    [HttpGet("web-events"), HasPermission(WebEventValue.WebEvent, Operation.Read)]
    public async Task<IActionResult> WebEvents(CancellationToken ct) =>
        Ok(await _db.Database.SqlQueryRaw<WebEventRowDto>("SELECT WebEventId, FormName, ActionName, Description FROM dbo.WebEvents WHERE Module = 'BCSHRS' ORDER BY FormName, WebEventId").ToListAsync(ct));

    /// <summary>LEGACY WebEventController.Post: Module is forced to BCSHRS; with an Id it is a Save.</summary>
    [HttpPost("web-events"), HasPermission(WebEventValue.WebEvent, Operation.Save)]
    public async Task<IActionResult> SaveWebEvent(WebEventRequest r, CancellationToken ct)
    {
        if (r.Id is null)
            await _db.Database.ExecuteSqlRawAsync("INSERT INTO dbo.WebEvents (FormName, ActionName, Description, Module) VALUES ({0}, {1}, {2}, 'BCSHRS')", [r.FormName.Trim(), r.ActionName?.Trim() ?? "", r.Description?.Trim() ?? ""], ct);
        else
            await _db.Database.ExecuteSqlRawAsync("UPDATE dbo.WebEvents SET FormName = {0}, ActionName = {1}, Description = {2}, Module = 'BCSHRS' WHERE WebEventId = {3}", [r.FormName.Trim(), r.ActionName?.Trim() ?? "", r.Description?.Trim() ?? "", r.Id], ct);
        return Ok(new { message = "Successful." });
    }

    /// <summary>LEGACY DeleteWebEvent (needs the Create flag): an event still granted to a role fails on its foreign key.</summary>
    [HttpDelete("web-events/{id:int}"), HasPermission(WebEventValue.WebEvent, Operation.Create)]
    public async Task<IActionResult> DeleteWebEvent(int id, CancellationToken ct)
    {
        try { await _db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.WebEvents WHERE WebEventId = {0}", [id], ct); }
        catch (DbUpdateException) { return Msg("This web event is still granted to a role."); }
        return Ok(new { message = "Successful." });
    }

    // ---- role web reports (menu 7: page has no gate; Save / Delete need the Role Web Menu flags, as legacy) ------------------------------------
    [HttpGet("role-web-reports"), HasPermission(WebEventValue.RoleWebEvent, Operation.Read)]       // FIXED: the list had no gate (menu 7)
    public async Task<IActionResult> RoleReports([FromQuery] Guid? roleId, CancellationToken ct)
    {
        var events = await _db.Database.SqlQueryRaw<WebEventRowDto>("SELECT WebEventId, FormName, ActionName, Description FROM dbo.WebEvents WHERE Module = 'BCSHRS' ORDER BY FormName, WebEventId").ToListAsync(ct);
        var flags = roleId is null ? [] : await _db.Database.SqlQueryRaw<RoleEventFlagsDto>(
            @"SELECT WebEventId, ISNULL(CanRead, 0) AS CanRead, ISNULL(CanCreate, 0) AS CanCreate, ISNULL(CanUpdate, 0) AS CanUpdate, ISNULL(CanDelete, 0) AS CanDelete
              FROM dbo.RoleWebEvents WHERE RoleId = {0} AND Module = 'BCSHRS'", roleId.Value).ToListAsync(ct);
        var byEvent = flags.GroupBy(f => f.WebEventId).ToDictionary(g => g.Key, g => g.Last());
        return Ok(new
        {
            roles = await _db.Roles.OrderBy(x => x.Name).Select(x => new { id = x.Id, name = x.Name }).ToListAsync(ct),
            salaryEventIds = SalaryCreationEvents,
            reports = events.Select(e =>
            {
                byEvent.TryGetValue(e.WebEventId, out var f);
                return new { e.WebEventId, e.FormName, e.ActionName, e.Description, canRead = f?.CanRead ?? false, canCreate = f?.CanCreate ?? false, canUpdate = f?.CanUpdate ?? false, canDelete = f?.CanDelete ?? false };
            }),
        });
    }

    [HttpPost("role-web-reports"), HasPermission(WebEventValue.RoleWebMenu, Operation.Create)]
    public async Task<IActionResult> SaveRoleReports(SaveRoleEventsRequest r, CancellationToken ct)
    {
        if (!await _db.Roles.AnyAsync(x => x.Id == r.RoleId, ct)) return Msg("Select role.");
        var items = r.Reports ?? [];
        if (items.Count(i => SalaryCreationEvents.Contains(i.WebEventId) && i.CanRead) > 1) return Msg("You can't select more than one role for salary creation.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.RoleWebEvents WHERE RoleId = {0} AND Module = 'BCSHRS'", [r.RoleId], ct);
        foreach (var i in items)
            await _db.Database.ExecuteSqlRawAsync(
                "INSERT INTO dbo.RoleWebEvents (RoleId, WebEventId, CanRead, CanCreate, CanUpdate, CanDelete, Module) VALUES ({0}, {1}, {2}, {3}, {4}, {5}, 'BCSHRS')",
                [r.RoleId, i.WebEventId, i.CanRead, i.CanCreate, i.CanUpdate, i.CanDelete], ct);
        await tx.CommitAsync(ct);
        return Ok(new { message = "Saved Role Information." });
    }

    [HttpDelete("role-web-reports/{roleId:guid}"), HasPermission(WebEventValue.RoleWebMenu, Operation.Delete)]
    public async Task<IActionResult> DeleteRoleReports(Guid roleId, CancellationToken ct)
    {
        await _db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.RoleWebEvents WHERE RoleId = {0} AND Module = 'BCSHRS'", [roleId], ct);
        return Ok(new { message = "Successful." });
    }
}
