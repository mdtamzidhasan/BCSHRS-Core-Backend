using System.Security.Claims;
using BCSHRS.Data;
using Microsoft.AspNetCore.Authorization;

namespace BCSHRS.Security;

/// <summary>
/// Audit logging L5: only a <b>super admin</b> may read the activity log. A super admin is a desktop (admin) user whose name has an <b>active</b> row in TT_SuperAdmin on BCSHRS1,
/// the same list as the "Create Super Admin" page. It is read on every request (no cache), so taking a super admin off that page takes effect at once.
/// </summary>
public sealed class SuperAdminRequirement : IAuthorizationRequirement;

public sealed class SuperAdminService(IDesktopDirectory desktop)
{
    public async Task<bool> IsSuperAdminAsync(ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (user.Identity?.IsAuthenticated != true || user.FindFirstValue("userType") != TokenService.Desktop) return false;
        var name = user.FindFirstValue("name");
        if (string.IsNullOrWhiteSpace(name)) return false;
        var list = await desktop.ListSuperAdminsAsync(ct);
        return list.Any(s => s.IsActive && string.Equals(s.UserName.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class SuperAdminHandler(SuperAdminService superAdmins) : AuthorizationHandler<SuperAdminRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SuperAdminRequirement requirement)
    {
        var http = context.Resource as HttpContext;
        if (await superAdmins.IsSuperAdminAsync(context.User, http?.RequestAborted ?? default))
        {
            context.Succeed(requirement);
            return;
        }
        // only a desktop admin is logged here: anyone else is already refused by the desktop claim of the policy
        if (http is not null && context.User.FindFirstValue("userType") == TokenService.Desktop)
            http.Audit(new ActivityEvent(ActivityCategory.Security, "PermissionDenied", ActivityOutcome.Denied, TargetType: "SuperAdmin",
                Details: $"Not a super admin; {http.Request.Method} {http.Request.Path}"));
    }
}
