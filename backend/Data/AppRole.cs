using Microsoft.AspNetCore.Identity;

namespace BCSHRS.Data;

/// <summary>ASP.NET Core Identity role, table dbo.AspNetRoles in BCSHRS_idp (Guid key = legacy aspnet_Roles.RoleId).</summary>
public class AppRole : IdentityRole<Guid>
{
    public string? Description { get; set; }
    public int? RoleOrder { get; set; }
}
