using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Controllers.AdminPages;

// ---- rows read with SqlQueryRaw (property names = column aliases) ---------------------------------------------------------------------------
public class MenuRowDto { public int MenuId { get; set; } public string? MenuName { get; set; } public string? MenuLocation { get; set; } public int ParentId { get; set; } }
public class RoleMenuFlagsDto { public int MenuId { get; set; } public bool Active { get; set; } public bool CanCreate { get; set; } public bool CanUpdate { get; set; } public bool CanDelete { get; set; } }
public class RoleRowDto { public Guid Id { get; set; } public string? Name { get; set; } public string? Description { get; set; } public int UserCount { get; set; } }
public class CompanyRowDto { public int Id { get; set; } public string? CompanyCode { get; set; } public string? Cname { get; set; } public string? Type { get; set; } }

public record MenuTreeNode(int MenuId, string? MenuName, string? MenuLocation, List<MenuTreeNode> Children);
public record RoleNameRequest([Required, StringLength(256)] string RoleName);
public record CompanyRequest([Required, StringLength(10)] string CompanyCode, [Required, StringLength(150)] string CompanyName, string? Domain);
public record WebMenuRequest(int? Id, [Required, StringLength(150)] string MenuName, [StringLength(150)] string? MenuLocation, int ParentId);
public record RoleMenuItem(int MenuId, bool Active, bool CanCreate, bool CanUpdate, bool CanDelete);
public record SaveRoleMenusRequest([Required] Guid RoleId, List<RoleMenuItem>? Menus);

/// <summary>
/// Admin access management for the React admin area. Ports of the Laravel pages: sidebar menu (Employer.aspx GetSQLMenu), Roles (menu 4),
/// Companies (menu 23), Web Menu catalogue (menu 8) and Role Web Menu (menu 9). Desktop admins only; every action checks the legacy
/// tbl_RoleWebMenu flag of its menu through [HasPermission], like the Laravel 'web-menu' / 'web-menu-action' middleware.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminAccessController : ControllerBase, IActionFilter
{
    public static readonly string[] Domains = ["BCSHRS1", "BCSHRS2"];

    private readonly IdpDbContext _db;
    private readonly PermissionService _permissions;
    public AdminAccessController(IdpDbContext db, PermissionService permissions) { _db = db; _permissions = permissions; }

    /// <summary>Members (api/auth tokens) have no business here: only the desktop-admin token (userType = desktop) passes.</summary>
    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private static IActionResult Msg(string message) => new BadRequestObjectResult(new { message });

    // ---- sidebar menu ------------------------------------------------------------------------------------------------------------------------
    /// <summary>LEGACY Employer.aspx GetSQLMenu: the Active menu rows of the admin's role; ParentId 0 rows are the menus, their children the items.</summary>
    [HttpGet("menu")]
    public async Task<IActionResult> Menu(CancellationToken ct)
    {
        var roleId = await CurrentRoleAsync(ct);
        if (roleId is null) return Ok(Array.Empty<MenuTreeNode>());

        var rows = await _db.Database.SqlQueryRaw<MenuRowDto>(
            @"SELECT m.MenuId, m.MenuName, m.MenuLocation, m.ParentId FROM dbo.tbl_RoleWebMenu r JOIN dbo.tbl_WebMenu m ON r.MenuId = m.MenuId
              WHERE m.Module = 'BCSHRS' AND r.Active = 1 AND r.RoleId = {0} ORDER BY m.MenuName", roleId.Value).ToListAsync(ct);

        var tree = rows.Where(x => x.ParentId == 0)
            .Select(p => new MenuTreeNode(p.MenuId, p.MenuName, p.MenuLocation,
                rows.Where(c => c.ParentId == p.MenuId).Select(c => new MenuTreeNode(c.MenuId, c.MenuName, c.MenuLocation, [])).ToList()))
            .ToList();
        return Ok(tree);
    }

    private async Task<Guid?> CurrentRoleAsync(CancellationToken ct)
    {
        var name = User.FindFirstValue("name");
        return name is not null && int.TryParse(User.FindFirstValue("companyProfileId"), out var company) ? await _permissions.GetRoleIdAsync(name, company, ct) : null;
    }

    // ---- roles (menu 4) ----------------------------------------------------------------------------------------------------------------------
    [HttpGet("roles"), HasPermission(WebEventValue.RoleManagement, Operation.Read)]
    public async Task<IActionResult> Roles(CancellationToken ct) =>
        Ok(await _db.Database.SqlQueryRaw<RoleRowDto>(
            @"SELECT r.Id, r.Name, r.Description,
                     (SELECT COUNT(*) FROM dbo.UserInRoles u WHERE u.RoleId = r.Id) + (SELECT COUNT(*) FROM dbo.AspNetUserRoles x WHERE x.RoleId = r.Id) AS UserCount
              FROM dbo.AspNetRoles r ORDER BY r.Name").ToListAsync(ct));

    /// <summary>LEGACY roles.aspx Button2_Click + Roles.CreateRole: the .NET provider messages; a name that exists (case-insensitive) is refused.</summary>
    [HttpPost("roles"), HasPermission(WebEventValue.RoleManagement, Operation.Create), HasPermission(WebEventValue.RoleManagement, Operation.Read)]       // legacy Page_Load: the Active flag on every request
    public async Task<IActionResult> CreateRole(RoleNameRequest r, CancellationToken ct)
    {
        var name = r.RoleName;          // as typed, like Roles.CreateRole(NewRole.Text)
        if (name.Trim().Length == 0) return Msg("The parameter 'roleName' must not be empty.");
        if (name.Contains(',')) return Msg("The role name cannot contain commas.");
        if (await _db.Roles.AnyAsync(x => x.NormalizedName == name.ToUpper(), ct)) return Msg($"The role '{name}' already exists.");
        _db.Roles.Add(new AppRole { Id = Guid.NewGuid(), Name = name, NormalizedName = name.ToUpperInvariant(), ConcurrencyStamp = Guid.NewGuid().ToString() });
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = "The new role was added." });
    }

    /// <summary>LEGACY aspnet_Roles_DeleteRole(@DeleteOnlyIfRoleIsEmpty = 1): a role that still has users stays.</summary>
    [HttpDelete("roles"), HasPermission(WebEventValue.RoleManagement, Operation.Delete), HasPermission(WebEventValue.RoleManagement, Operation.Read)]
    public async Task<IActionResult> DeleteRole([FromQuery, Required] string roleName, CancellationToken ct)
    {
        var role = await _db.Roles.FirstOrDefaultAsync(x => x.NormalizedName == roleName.ToUpper(), ct);
        if (role is null) return Msg($"Role '{roleName}' was not found.");
        var users = await _db.Database.SqlQueryRaw<int>(
            "SELECT (SELECT COUNT(*) FROM dbo.UserInRoles WHERE RoleId = {0}) + (SELECT COUNT(*) FROM dbo.AspNetUserRoles WHERE RoleId = {0}) AS Value", role.Id).SingleAsync(ct);
        if (users > 0) return Msg("This role cannot be deleted because there are users present in it.");
        _db.Roles.Remove(role);
        await _db.SaveChangesAsync(ct);
        return Ok(new { message = $"Role '{role.Name}' was deleted." });
    }

    // ---- companies (menu 23) -----------------------------------------------------------------------------------------------------------------
    [HttpGet("companies"), HasPermission(WebEventValue.AddCompany, Operation.Read)]
    public async Task<IActionResult> Companies(CancellationToken ct) =>
        Ok(new
        {
            domains = Domains,
            companies = await _db.Database.SqlQueryRaw<CompanyRowDto>("SELECT id AS Id, company_code AS CompanyCode, cname AS Cname, type AS Type FROM dbo.CompanyProfile ORDER BY id").ToListAsync(ct),
        });

    [HttpPost("companies"), HasPermission(WebEventValue.AddCompany, Operation.Read)]
    public async Task<IActionResult> CreateCompany(CompanyRequest r, CancellationToken ct)
    {
        var domain = Domains.Contains(r.Domain) ? r.Domain! : Domains[0];
        await _db.Database.ExecuteSqlRawAsync("INSERT INTO dbo.CompanyProfile (company_code, cname, type, module) VALUES ({0}, {1}, {2}, 'BCSHRS')", [r.CompanyCode.Trim(), r.CompanyName.Trim(), domain], ct);
        return Ok(new { message = "insert successful." });
    }

    [HttpPut("companies/{id:int}"), HasPermission(WebEventValue.AddCompany, Operation.Read)]
    public async Task<IActionResult> UpdateCompany(int id, CompanyRequest r, CancellationToken ct)
    {
        // The company's own domain stays allowed even when it is not BCSHRS1/BCSHRS2 (the Laravel port's rule).
        var current = await _db.Database.SqlQueryRaw<string>("SELECT type AS Value FROM dbo.CompanyProfile WHERE id = {0}", id).FirstOrDefaultAsync(ct);
        var domain = r.Domain is not null && (Domains.Contains(r.Domain) || r.Domain == current) ? r.Domain : Domains[0];
        var n = await _db.Database.ExecuteSqlRawAsync("UPDATE dbo.CompanyProfile SET company_code = {0}, cname = {1}, type = {2} WHERE id = {3}", [r.CompanyCode.Trim(), r.CompanyName.Trim(), domain, id], ct);
        return n == 0 ? NotFound(new { message = "Company not found." }) : Ok(new { message = "Update successfully." });
    }

    [HttpDelete("companies/{id:int}"), HasPermission(WebEventValue.AddCompany, Operation.Read)]
    public async Task<IActionResult> DeleteCompany(int id, CancellationToken ct)
    {
        try
        {
            var n = await _db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.CompanyProfile WHERE id = {0}", [id], ct);
            return n == 0 ? Msg("Can't delete Domain.") : Ok(new { message = "Delete successful." });
        }
        catch (DbUpdateException) { return Msg("Can't delete Domain: it is still in use."); }   // FK from UserInRoles
    }

    // ---- web menu catalogue (menu 8) ---------------------------------------------------------------------------------------------------------
    [HttpGet("menu-catalogue"), HasPermission(WebEventValue.WebMenu, Operation.Read)]
    public async Task<IActionResult> Catalogue(CancellationToken ct) =>
        Ok(await _db.Database.SqlQueryRaw<MenuRowDto>("SELECT MenuId, MenuName, MenuLocation, ParentId FROM dbo.tbl_WebMenu WHERE Module = 'BCSHRS' ORDER BY MenuId").ToListAsync(ct));

    [HttpPost("menu-catalogue"), HasPermission(WebEventValue.WebMenu, Operation.Create)]
    public async Task<IActionResult> SaveCatalogue(WebMenuRequest r, CancellationToken ct)
    {
        if (r.Id is null)
            await _db.Database.ExecuteSqlRawAsync("INSERT INTO dbo.tbl_WebMenu (MenuName, MenuLocation, ParentId, Module) VALUES ({0}, {1}, {2}, 'BCSHRS')", [r.MenuName.Trim(), r.MenuLocation?.Trim() ?? "", r.ParentId], ct);
        else
            await _db.Database.ExecuteSqlRawAsync("UPDATE dbo.tbl_WebMenu SET MenuName = {0}, MenuLocation = {1}, ParentId = {2}, Module = 'BCSHRS' WHERE MenuId = {3}", [r.MenuName.Trim(), r.MenuLocation?.Trim() ?? "", r.ParentId, r.Id], ct);
        return Ok(new { message = "Saved." });
    }

    /// <summary>LEGACY DeleteWebMenu: the menu's tbl_RoleWebMenu rows stay (as legacy). Delete needs the Create flag, as legacy.</summary>
    [HttpDelete("menu-catalogue/{id:int}"), HasPermission(WebEventValue.WebMenu, Operation.Create)]
    public async Task<IActionResult> DeleteCatalogue(int id, CancellationToken ct)
    {
        await _db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.tbl_WebMenu WHERE MenuId = {0}", [id], ct);
        return Ok(new { message = "Deleted." });
    }

    // ---- role web menu matrix (menu 9) -------------------------------------------------------------------------------------------------------
    /// <summary>The roles and, for the picked role, every BCSHRS menu with that role's flags (no row = all false).</summary>
    [HttpGet("role-web-menus"), HasPermission(WebEventValue.RoleWebMenu, Operation.Read)]
    public async Task<IActionResult> RoleMenus([FromQuery] Guid? roleId, CancellationToken ct)
    {
        var roles = await _db.Roles.OrderBy(x => x.Name).Select(x => new { id = x.Id, name = x.Name }).ToListAsync(ct);
        var menus = await _db.Database.SqlQueryRaw<MenuRowDto>("SELECT MenuId, MenuName, MenuLocation, ParentId FROM dbo.tbl_WebMenu WHERE Module = 'BCSHRS' ORDER BY MenuName").ToListAsync(ct);
        var flags = roleId is null ? [] : await _db.Database.SqlQueryRaw<RoleMenuFlagsDto>(
            @"SELECT MenuId, ISNULL(Active, 0) AS Active, ISNULL(CanCreate, 0) AS CanCreate, ISNULL(CanUpdate, 0) AS CanUpdate, ISNULL(CanDelete, 0) AS CanDelete
              FROM dbo.tbl_RoleWebMenu WHERE RoleId = {0}", roleId.Value).ToListAsync(ct);
        var byMenu = flags.GroupBy(f => f.MenuId).ToDictionary(g => g.Key, g => g.Last());

        return Ok(new
        {
            roles,
            menus = menus.Select(m =>
            {
                byMenu.TryGetValue(m.MenuId, out var f);
                return new { m.MenuId, m.MenuName, m.MenuLocation, m.ParentId, active = f?.Active ?? false, canCreate = f?.CanCreate ?? false, canUpdate = f?.CanUpdate ?? false, canDelete = f?.CanDelete ?? false };
            }),
        });
    }

    /// <summary>LEGACY CreateRoleWebMenu: replaces the role's rows (every listed menu inserted, all-false ones too) in one transaction.</summary>
    [HttpPost("role-web-menus"), HasPermission(WebEventValue.RoleWebMenu, Operation.Create)]
    public async Task<IActionResult> SaveRoleMenus(SaveRoleMenusRequest r, CancellationToken ct)
    {
        if (!await _db.Roles.AnyAsync(x => x.Id == r.RoleId, ct)) return Msg("Select role.");
        // legacy: the role comes from the first row; an empty list failed (NullReference) before anything was deleted. Here: refused the same way, nothing changes.
        if (r.Menus is null || r.Menus.Count == 0) return Msg("Nothing to save: the menu list is empty.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.tbl_RoleWebMenu WHERE RoleId = {0}", [r.RoleId], ct);
        foreach (var m in r.Menus ?? [])
            await _db.Database.ExecuteSqlRawAsync(
                "INSERT INTO dbo.tbl_RoleWebMenu (RoleId, MenuId, Active, CanCreate, CanUpdate, CanDelete) VALUES ({0}, {1}, {2}, {3}, {4}, {5})",
                [r.RoleId, m.MenuId, m.Active, m.CanCreate, m.CanUpdate, m.CanDelete], ct);
        await tx.CommitAsync(ct);
        _permissions.Invalidate(r.RoleId);
        return Ok(new { message = "Saved Role Information." });
    }
}
