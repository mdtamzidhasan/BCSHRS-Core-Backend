using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Controllers.AdminPages;

public record CreateMemberRequest(
    [Required, StringLength(120)] string UserName, [Required, EmailAddress, StringLength(100)] string Email,
    [Required] string Password, [Required] string ConfirmPassword, [Required] int CompanyId, [Required] Guid RoleId,
    [StringLength(20)] string? EmployeeId, bool IsApproved);
public record SuperAdminRequest(int? Id, [Required, StringLength(100)] string UserName, [Required] string Domain, bool IsActive);
public record ReportAccessRequest(
    bool Payslip, bool EmployeeDetails, bool InvestmentLetter, bool TaxComputationMonthly, bool TaxComputationYearly, bool PfCertificate,
    bool SalaryCertificate, bool CostToTheCompany, bool Pdf, bool RecognizedPf);
public record MonthlyAccessRequest(string? MonthlyAccess, string? Month, int MonthNo);

/// <summary>
/// The rest of the admin "access management" pages: create a member user (Add User), super admins, payroll / monthly report access of the admin's own
/// company, Upload Header and the invalid-credential report. Same gate as the other admin controllers: the desktop-admin token only.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminMiscController : ControllerBase, IActionFilter
{
    private static readonly string[] SuperAdminDomains = ["BCSHRS1", "BCSHRS2"];
    private static readonly string[] ImageTypes = ["Header", "Footer", "Signature", "Logo"];
    private const long MaxImageBytes = 1048576;

    private readonly IdpDbContext _db;
    private readonly UserAdminService _users;
    private readonly IDesktopDirectory _desktop;
    private readonly ICompanyLookup _companies;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<AdminMiscController> _log;

    public AdminMiscController(IdpDbContext db, UserAdminService users, IDesktopDirectory desktop, ICompanyLookup companies, IConfiguration config, IWebHostEnvironment env, ILogger<AdminMiscController> log)
    { _db = db; _users = users; _desktop = desktop; _companies = companies; _config = config; _env = env; _log = log; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private static IActionResult Msg(string message) => new BadRequestObjectResult(new { message });

    /// <summary>The company code and database (BCSHRS1..4) of the admin's token.</summary>
    private async Task<(string Code, string Domain)?> OwnCompanyAsync(CancellationToken ct)
    {
        var code = User.FindFirstValue("companyCode");
        if (string.IsNullOrEmpty(code)) return null;
        var c = await _companies.GetCompanyAsync(code, ct);
        return c is null ? null : (code, c.Value.Domain);
    }

    // ---- create a member (AdminPages/add_user.aspx, menu 15 Create) ----------------------------------------------------------------------------
    /// <summary>Companies and the "member" role for the create form (the legacy page offers no other role).</summary>
    [HttpGet("users/create-options"), HasPermission(WebEventValue.AddUser, Operation.Read)]
    public async Task<IActionResult> CreateOptions(CancellationToken ct) => Ok(new
    {
        companies = await _db.Database.SqlQueryRaw<CompanyRowDto>("SELECT id AS Id, company_code AS CompanyCode, cname AS Cname, type AS Type FROM dbo.CompanyProfile ORDER BY cname").ToListAsync(ct),
        roles = await _db.Roles.Where(r => r.Name != null && r.Name.ToLower() == "member").Select(r => new { id = r.Id, name = r.Name }).ToListAsync(ct),
    });

    [HttpPost("users"), HasPermission(WebEventValue.AddUser, Operation.Create), HasPermission(WebEventValue.AddUser, Operation.Read)]       // legacy Page_Load: the page needs the Active flag of its menu on every request, also when the Create flag is set
    public async Task<IActionResult> CreateMember(CreateMemberRequest r, CancellationToken ct)
    {
        if (r.Password != r.ConfirmPassword) return Msg("The password and confirmation password do not match.");
        var role = await _db.Roles.Where(x => x.Id == r.RoleId).Select(x => x.Name).FirstOrDefaultAsync(ct);
        if (role is null) return Msg("The selected role is invalid.");
        var company = (await _db.Database.SqlQueryRaw<CompanyRowDto>("SELECT id AS Id, company_code AS CompanyCode, cname AS Cname, type AS Type FROM dbo.CompanyProfile WHERE id = {0}", r.CompanyId).ToListAsync(ct)).FirstOrDefault();
        if (company is null) return Msg("The selected company is invalid.");

        var res = await _users.AddMemberAsync(role.ToLowerInvariant(), r.UserName.Trim(), r.Password, r.Email.Trim(), company.CompanyCode, r.EmployeeId?.Trim(), r.IsApproved, ct);
        return res.Ok ? Ok(new { message = UserAdminService.Created }) : Msg(res.Error!);
    }

    // ---- super admins (Member/SuperAdminUI.aspx had no menu gate, only the admin session: any admin could add or remove super admins; FIXED, menu 26 "Create Super Admin" is required now) -----------------------------------------------------------
    [HttpGet("super-admin"), HasPermission(WebEventValue.CreateSuperAdmin, Operation.Read)]
    public async Task<IActionResult> SuperAdmins(CancellationToken ct) => Ok(new
    {
        superAdmins = await _desktop.ListSuperAdminsAsync(ct),
        users = (await _desktop.ListUsersAsync(ct)).Select(u => u.UserName),
        domains = SuperAdminDomains,
    });

    /// <summary>
    /// Saved on the database of the chosen domain, but the list only reads BCSHRS1 (legacy): a super admin saved for BCSHRS2 lands in that
    /// database and is not listed here. The legacy threw "Can't update user details..." when no row was written.
    /// </summary>
    [HttpPost("super-admin"), HasPermission(WebEventValue.CreateSuperAdmin, Operation.Save)]
    public async Task<IActionResult> SaveSuperAdmin(SuperAdminRequest r, CancellationToken ct)
    {
        if (!SuperAdminDomains.Contains(r.Domain)) return Msg("Domain must be BCSHRS1 or BCSHRS2.");
        try
        {
            var rows = await _desktop.SaveSuperAdminAsync(r.Id, r.UserName.Trim(), r.Domain, r.IsActive, ct);
            if (rows == 0) return Msg("Can't update user details as it has been updated by someone else");
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) { _log.LogWarning(ex, "Saving the super admin failed."); return Msg("The super admin could not be saved."); }
        return Ok(new { message = "Success." });
    }

    [HttpDelete("super-admin/{id:int}"), HasPermission(WebEventValue.CreateSuperAdmin, Operation.Delete)]
    public async Task<IActionResult> DeleteSuperAdmin(int id, CancellationToken ct)
    {
        try
        {
            if (await _desktop.DeleteSuperAdminAsync(id, ct) == 0) return Msg("Can't delete User In Roles.");
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) { _log.LogWarning(ex, "Deleting the super admin failed."); return Msg("The super admin could not be deleted."); }
        return Ok(new { message = "Success." });
    }

    // ---- payroll report access (menu 11) and monthly report access (menu 12): the admin's own company -------------------------------------------
    [HttpGet("payroll-report-access"), HasPermission(WebEventValue.PayrollReportAccess, Operation.Read)]
    public async Task<IActionResult> PayrollAccess(CancellationToken ct)
    {
        var own = await OwnCompanyAsync(ct);
        var a = own is null ? null : await _desktop.GetReportAccessAsync(own.Value.Domain, own.Value.Code, ct);
        if (a is null) return NotFound(new { message = "Company not found." });
        return Ok(new { a.Payslip, a.EmployeeDetails, a.InvestmentLetter, a.TaxComputationMonthly, a.TaxComputationYearly, a.PfCertificate, a.SalaryCertificate, a.CostToTheCompany, a.Pdf, a.RecognizedPf });
    }

    [HttpPost("payroll-report-access"), HasPermission(WebEventValue.PayrollReportAccess, Operation.Create)]
    public async Task<IActionResult> SavePayrollAccess(ReportAccessRequest r, CancellationToken ct)
    {
        var own = await OwnCompanyAsync(ct);
        var current = own is null ? null : await _desktop.GetReportAccessAsync(own.Value.Domain, own.Value.Code, ct);
        if (own is null || current is null) return NotFound(new { message = "Company not found." });
        await _desktop.UpdateReportAccessAsync(own.Value.Domain, own.Value.Code, current with
        {
            Payslip = r.Payslip, EmployeeDetails = r.EmployeeDetails, InvestmentLetter = r.InvestmentLetter, TaxComputationMonthly = r.TaxComputationMonthly,
            TaxComputationYearly = r.TaxComputationYearly, PfCertificate = r.PfCertificate, SalaryCertificate = r.SalaryCertificate,
            CostToTheCompany = r.CostToTheCompany, Pdf = r.Pdf, RecognizedPf = r.RecognizedPf,
        }, ct);
        return Ok(new { message = "update company data.." });
    }

    [HttpGet("monthly-payroll-report-access"), HasPermission(WebEventValue.MonthlyPayrollReportAccess, Operation.Read)]
    public async Task<IActionResult> MonthlyAccess(CancellationToken ct)
    {
        var own = await OwnCompanyAsync(ct);
        var a = own is null ? null : await _desktop.GetReportAccessAsync(own.Value.Domain, own.Value.Code, ct);
        if (a is null) return NotFound(new { message = "Company not found." });
        var cm = a.CurrentMonth;
        return Ok(new { currentMonth = cm, month = cm > 0 ? $"{cm / 100:0000}-{cm % 100:00}" : "", enableAll = cm <= 0, noOfMonth = a.NoOfMonth });
    }

    /// <summary>Legacy MonthlyPayrollReportAccess.aspx/Save + monthlyreportaccess.js: "Disable" sends the typed month (date picker "MMM-yyyy"; "yyyy-MM" works too), "Enable all" sends "0". The text goes through DateTime.TryParse: year * 100 + month is saved, anything that does not parse saves 0. The number of months is saved as it comes. Create flag, as legacy.</summary>
    [HttpPost("monthly-payroll-report-access"), HasPermission(WebEventValue.MonthlyPayrollReportAccess, Operation.Create)]
    public async Task<IActionResult> SaveMonthlyAccess(MonthlyAccessRequest r, CancellationToken ct)
    {
        var own = await OwnCompanyAsync(ct);
        if (own is null) return NotFound(new { message = "Company not found." });
        var text = r.MonthlyAccess == "Disable" ? r.Month : "0";          // monthlyreportaccess.js
        var abs = DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date) ? date.Year * 100 + date.Month : 0;
        await _desktop.UpdateMonthlyAccessAsync(own.Value.Domain, own.Value.Code, abs, r.MonthNo, ct);
        return Ok(new { message = "Save successful.To see it in action you must login again." });
    }

    // ---- upload header (AdminPages/UploadHeader.aspx, menu 24) ---------------------------------------------------------------------------------
    [HttpGet("upload-header"), HasPermission(WebEventValue.UploadHeader, Operation.Read)]
    public IActionResult UploadHeaderTypes() => Ok(new { types = ImageTypes });

    /// <summary>
    /// Gate = the page flag only (Read): the legacy page checks the menu once when it opens and the upload button has no Create check. Checks in the legacy order (no file, extension, undecodable image, a Logo over 100x100, over 1 MB), writes images/{code}_header|footer|signature.ext
    /// (logo: images/logo/{code}_logo.ext) under the upload root and saves the path in TT_COMPANIES. Same as the legacy: the typed extension, the company code as it is, Footer
    /// goes through sp_SaveHeader (the legacy bug). An unknown type means Header.
    /// </summary>
    [HttpPost("upload-header"), HasPermission(WebEventValue.UploadHeader, Operation.Read), RequestSizeLimit(4 * 1048576)]
    public async Task<IActionResult> UploadHeader([FromForm] string? imageType, IFormFile? file, CancellationToken ct)
    {
        var type = ImageTypes.Contains(imageType) ? imageType! : "Header";
        if (file is null || file.Length == 0) return Msg("Please select a file.");

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".png" or ".gif" or ".jpeg")) return Msg("This file extension not permitted: " + ext);

        byte[] bytes;
        await using (var ms = new MemoryStream()) { await file.CopyToAsync(ms, ct); bytes = ms.ToArray(); }
        var info = ImageSniffer.Read(bytes);
        if (info is null) return Msg("Parameter is not valid.");
        // legacy: the saved extension is the typed one (nameArray[1]); here the typed LAST extension, which the check above limits to jpg / png / gif / jpeg
        var realExt = Path.GetExtension(file.FileName).TrimStart('.');      // keeps the typed case, like the legacy

        if (type == "Logo" && !(info.Value.Width <= 100 && info.Value.Height <= 100)) return Msg("Image for logo should be identical. ");
        if (bytes.Length > MaxImageBytes) return Msg("File is too big.");

        var own = await OwnCompanyAsync(ct);
        if (own is null) return Msg("Company not found.");
        var safe = own.Value.Code;                                                   // legacy: the company code as it is
        if (safe.IndexOfAny(['/', '\\']) >= 0 || safe.Contains("..")) return Msg("Company not found.");      // a code from the database, but never let it leave the folder
        var path = type switch
        {
            "Header" => $"images/{safe}_header.{realExt}",
            "Footer" => $"images/{safe}_footer.{realExt}",
            "Signature" => $"images/{safe}_signature.{realExt}",
            _ => $"images/logo/{safe}_logo.{realExt}".Replace("&", "_"),      // legacy: only the logo path replaced "&"
        };

        var full = Path.Combine(UploadRoot(), path.Replace('/', Path.DirectorySeparatorChar));
        var existed = System.IO.File.Exists(full);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await System.IO.File.WriteAllBytesAsync(full, bytes, ct);
            await _desktop.SaveImagePathAsync(own.Value.Domain, own.Value.Code, type, path, ct);
        }
        catch (Exception ex)
        {
            if (!existed) { try { System.IO.File.Delete(full); } catch { /* nothing left to clean */ } }
            _log.LogError(ex, "Saving the {Type} image failed.", type);
            return Msg("The image could not be saved. Please try again or contact support.");
        }
        return Ok(new { message = "Image saved!", imageType = type, preview = path });
    }

    /// <summary>Where the images live: Upload:RootPath, or wwwroot of the app (Program.cs serves it as static files).</summary>
    public static string UploadRoot(IConfiguration config, IWebHostEnvironment env) =>
        config["Upload:RootPath"] is { Length: > 0 } p ? p : Path.Combine(env.ContentRootPath, "wwwroot");
    private string UploadRoot() => UploadRoot(_config, _env);

    // ---- invalid credential report (AdminPages/InvalidCredentials.aspx, menu 25) ----------------------------------------------------------------
    /// <summary>Failed logins of the admin's own company, 50 per page. The legacy report also showed the typed password; it is not part of this API.</summary>
    [HttpGet("invalid-credentials"), HasPermission(WebEventValue.InvalidCredentialReport, Operation.Read)]
    public async Task<IActionResult> InvalidCredentials(string? user, DateTime? dateFrom, DateTime? dateTo, string? sort, bool desc = true, int page = 1, CancellationToken ct = default)
    {
        if (user is { Length: > 0 } && !Regex.IsMatch(user, @"^[a-zA-Z0-9_ .\-]*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))) return Msg("Search is not valid.");
        var company = User.FindFirstValue("companyCode");
        var res = await _users.InvalidCredentialsAsync(user, dateFrom, dateTo, sort, desc, page, 50, ct, company);
        return Ok(res);
    }
}

/// <summary>Reads format and size of a JPEG / PNG / GIF from its first bytes (the legacy getimagesize); null for anything else.</summary>
internal static class ImageSniffer
{
    public static (string Format, int Width, int Height)? Read(byte[] b)
    {
        if (b.Length > 24 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
            return ("png", (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]);
        if (b.Length > 10 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8')
            return ("gif", b[6] | (b[7] << 8), b[8] | (b[9] << 8));
        if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) { i++; continue; }
                var marker = b[i + 1];
                if (marker is 0xFF) { i++; continue; }
                if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                    return ("jpeg", (b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                i += 2 + ((b[i + 2] << 8) | b[i + 3]);
            }
        }
        return null;
    }
}
