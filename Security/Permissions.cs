using BCSHRS.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace BCSHRS.Security;

/// <summary>Legacy flags of tbl_RoleWebMenu. Save = Create or Update (the legacy check in UserController.Post: CreateSelect || UpdateSelect).</summary>
public enum Operation { Read, Create, Update, Delete, Save }

/// <summary>
/// The legacy permission check, once instead of in every action:
/// user name + company -> role of that company in UserInRoles (RoleManager.GetRoleForUser) -> tbl_RoleWebMenu row of the menu
/// (WebMenuManager.GetRoleWebMenus) -> flag. Read = Active (the legacy "menu is visible" flag), Create/Update/Delete = CanCreate/CanUpdate/CanDelete.
/// The menu rows of a role are cached for a few minutes.
/// </summary>
public class PermissionService
{
    private readonly LegacySql _sql;
    private readonly IMemoryCache _cache;
    public PermissionService(LegacySql sql, IMemoryCache cache) { _sql = sql; _cache = cache; }

    public static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);

    public async Task<Guid?> GetRoleIdAsync(string userName, int companyProfileId, CancellationToken ct = default)
    {
        var roles = await _sql.GetUserRolesAsync(userName, ct);
        var r = roles.FirstOrDefault(x => x.CompanyProfileId == companyProfileId);      // legacy: first role of the company
        return r?.RoleId;
    }

    public async Task<IReadOnlyList<RoleMenuRow>> GetMenusAsync(Guid roleId, CancellationToken ct = default) =>
        await _cache.GetOrCreateAsync($"perm:{roleId}", async e => { e.AbsoluteExpirationRelativeToNow = CacheTime; return (IReadOnlyList<RoleMenuRow>)await _sql.GetRoleMenusAsync(roleId, ct); }) ?? [];

    public void Invalidate(Guid roleId) => _cache.Remove($"perm:{roleId}");

    public async Task<bool> HasAsync(string userName, int companyProfileId, int menuId, Operation op, CancellationToken ct = default)
    {
        var roleId = await GetRoleIdAsync(userName, companyProfileId, ct);
        if (roleId is null) return false;
        var m = (await GetMenusAsync(roleId.Value, ct)).FirstOrDefault(x => x.MenuId == menuId);
        if (m is null) return false;
        return op switch
        {
            Operation.Read => m.Active,
            Operation.Create => m.CanCreate,
            Operation.Update => m.CanUpdate,
            Operation.Delete => m.CanDelete,
            Operation.Save => m.CanCreate || m.CanUpdate,
            _ => false
        };
    }
}

/// <summary>[HasPermission(WebEventValue.UserRoles, Operation.Save)] on a controller or action.</summary>
public sealed class HasPermissionAttribute : AuthorizeAttribute
{
    public const string Prefix = "perm:";
    public HasPermissionAttribute(int menuId, Operation operation) => Policy = $"{Prefix}{menuId}:{operation}";
}

public sealed record PermissionRequirement(int MenuId, Operation Operation) : IAuthorizationRequirement;

public sealed class PermissionPolicyProvider : DefaultAuthorizationPolicyProvider
{
    public PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : base(options) { }

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(HasPermissionAttribute.Prefix, StringComparison.Ordinal))
        {
            var parts = policyName[HasPermissionAttribute.Prefix.Length..].Split(':');
            if (parts.Length == 2 && int.TryParse(parts[0], out var menu) && Enum.TryParse<Operation>(parts[1], out var op))
                return new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(menu, op)).Build();
        }
        return await base.GetPolicyAsync(policyName);
    }
}

public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    private readonly PermissionService _permissions;
    public PermissionHandler(PermissionService permissions) => _permissions = permissions;

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var name = context.User.FindFirstValue("name");
        if (name is null || !int.TryParse(context.User.FindFirstValue("companyProfileId"), out var company)) return;
        if (await _permissions.HasAsync(name, company, requirement.MenuId, requirement.Operation)) { context.Succeed(requirement); return; }
        // audit log (L3): an admin tried a page or action the role does not allow (the answer stays the normal 403)
        if (context.Resource is HttpContext http)
            http.Audit(new ActivityEvent(ActivityCategory.Security, "PermissionDenied", ActivityOutcome.Denied, "Menu", requirement.MenuId.ToString(),
                $"No {requirement.Operation} permission on menu {requirement.MenuId} for {http.Request.Method} {http.Request.Path.Value}."));
    }
}
