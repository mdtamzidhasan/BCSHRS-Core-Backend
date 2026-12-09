namespace BCSHRS.Services.DesktopProvider;

/// <summary>An admin (desktop user) logged in for one company: the legacy session's CurrentUser + UserRole + UserCompanyInfo.</summary>
public record DesktopPrincipal(
    string UserName, string FullName, string CompanyCode, string Domain, int CompanyProfileId,
    Guid RoleId, string RoleName, string? EmployeeCode, string Email, string Mobile);

/// <summary>
/// Rebuilds the principal of a desktop login from the live data (used when a login is finished and on every token refresh): the TT_USERS row must still
/// exist and not be locked out, and the user must still have a role for the company.
/// </summary>
public class DesktopSessionService
{
    private readonly IDesktopDirectory _desktop;
    private readonly LegacySql _sql;
    public DesktopSessionService(IDesktopDirectory desktop, LegacySql sql) { _desktop = desktop; _sql = sql; }

    public async Task<DesktopPrincipal?> ResolveAsync(string userName, string companyCode, CancellationToken ct = default)
    {
        var user = await _desktop.GetUserAsync(userName, ct);
        if (user is null || user.IsLockedOut) return null;
        var company = await _sql.GetCompanyAsync(companyCode, ct);
        if (company is null) return null;
        var role = (await _sql.GetUserRolesAsync(userName, ct)).FirstOrDefault(r => r.CompanyProfileId == company.Value.Id);
        if (role is null) return null;
        return new DesktopPrincipal(user.UserName, user.FullName, companyCode, company.Value.Domain, company.Value.Id,
            role.RoleId, role.RoleName, user.EmployeeCode, user.Email, user.Mobile);
    }
}
