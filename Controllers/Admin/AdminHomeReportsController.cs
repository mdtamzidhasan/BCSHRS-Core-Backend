using System.Security.Claims;
using System.Text.RegularExpressions;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 7, the admin home page (Member/Employer.aspx + Scripts/employeer.js): the nine report buttons for ONE employee or for a scope — 1 Single Employee, 2 All Employees, 3 Department (value = the department
/// name), 4 Costcenter (value = the code), 5 Employee Category (value = the category). The company and database come from the token (Session["UserCompanyInfo"]). A report needs the CanRead flag of the admin's
/// ROLE for its report event (the page showed only the buttons the role may select, see GET api/admin/reports/access; the buttons checked the flag again). The page itself has no menu check.
/// Answers: reports are HTML (<c>text/html</c>) or a PDF file; lists are JSON; 403 <c>{message}</c> without the flag; 404 <c>{message}</c> for the "no data" cases the legacy showed as a message.
/// </summary>
[ApiController]
[Route("api/admin/home-reports")]
[LogDataAccess]      // L7: every report GET is logged (who opened whose data); the lists and pickers below are [NoActivityLog]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public partial class AdminHomeReportsController : ControllerBase, IActionFilter
{
    public const string NoPayrollPermission = "Sorry, You have not enough permission to read payroll data.";
    private static readonly Regex IncomeYearPattern = new(@"^\d{4}-\d{4}$", RegexOptions.Compiled);

    private readonly ReportFoundationService _foundation;
    private readonly EmployeeBasicInfoService _lists;
    private readonly AdminHomeReportService _scope;
    private readonly MemberReportService _reports;
    private readonly PermissionService _permissions;
    private readonly IdpDbContext _db;
    private readonly IWebHostEnvironment _env;

    public AdminHomeReportsController(ReportFoundationService foundation, EmployeeBasicInfoService lists, AdminHomeReportService scope, MemberReportService reports, PermissionService permissions, IdpDbContext db, IWebHostEnvironment env)
    { _foundation = foundation; _lists = lists; _scope = scope; _reports = reports; _permissions = permissions; _db = db; _env = env; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private int ProfileId => int.TryParse(User.FindFirstValue("companyProfileId"), out var id) ? id : 0;

    private async Task<CompanyInformationModel> CompanyAsync(CancellationToken ct) =>
        await _foundation.GetCompanyAsync(Domain, User.FindFirstValue("companyCode") ?? "", ProfileId, ct) ?? throw new InvalidOperationException("Company not found.");

    /// <summary>The CanRead flag of the admin's role for a report event (RoleManager.GetRoleForUser + WebEventManager.GetRoleWebEvent).</summary>
    private async Task<bool> CanReadReportAsync(int webEventId, CancellationToken ct)
    {
        var name = User.FindFirstValue("name");
        var roleId = name is null ? null : await _permissions.GetRoleIdAsync(name, ProfileId, ct);
        if (roleId is null) return false;
        return await _db.Database.SqlQueryRaw<bool>(
            "SELECT CAST(ISNULL(MAX(CAST(CanRead AS int)), 0) AS bit) AS Value FROM dbo.RoleWebEvents WHERE RoleId = {0} AND WebEventId = {1} AND Module = 'BCSHRS'",
            roleId.Value, webEventId).SingleAsync(ct);
    }

    private IActionResult Html(MemberReportResult result) =>
        Content(result.Message ? $"<p class=\"report-message\">{result.Html}</p>" : result.Html, "text/html; charset=utf-8");

    private IActionResult Bad(string message) => BadRequest(new { message });
    private static bool ValidIncomeYear(string? y) => y is not null && IncomeYearPattern.IsMatch(y);
    private static string? ScopeProblem(int type, string? value) =>
        type is < 1 or > 5 ? "Scope must be 1 (single), 2 (all), 3 (department), 4 (costcenter) or 5 (employee category)."
        : type >= 3 && string.IsNullOrEmpty(value) ? "Select a value for the scope." : null;

    /// <summary>The company logo file for the PDF (null when missing); the path comes from the database and must stay inside the web root.</summary>
    private byte[]? LogoBytes(CompanyInformationModel company)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(company.LogoImagePath)) return null;
            var root = Path.GetFullPath(_env.WebRootPath ?? _env.ContentRootPath);
            var file = Path.GetFullPath(Path.Combine(root, company.LogoImagePath.TrimStart('~', '/', '\\')));
            return file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(file) ? System.IO.File.ReadAllBytes(file) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private string LogoUrl(CompanyInformationModel company) => $"{Request.Scheme}://{Request.Host}/{company.LogoImagePath}";

    // ---- the drop-downs of Page_Load ---------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// Page_Load of the page: every list of the filter area in one answer — incomeYears (text), months ({ value = month number, text = name }), pfYears, departments (the name is the value), costCenters
    /// ({ name, code }) and empCategories.
    /// </summary>
    [HttpGet("filters"), NoActivityLog]
    public async Task<IActionResult> Filters(CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var months = await _foundation.MonthListAsync(Domain, ct);
        return Ok(new
        {
            incomeYears = await _foundation.IncomeYearsAsync(Domain, company.CompanyCode, ct) ?? [],
            months = months.Select(m => new { value = m.Number, text = m.Name }),
            pfYears = await _foundation.PfYearsAsync(Domain, company.CompanyCode, ct),
            departments = (await _foundation.DepartmentsAsync(Domain, company.CompanyCode, ct)).Select(x => x.Name),
            costCenters = (await _foundation.CostCentersAsync(Domain, company.CompanyCode, ct)).Select(x => new { costcenterName = x.Name, costcenterCode = x.Code }),
            empCategories = await _lists.EmpCategoriesAsync(Domain, ct) ?? [],
        });
    }

    /// <summary>
    /// GetEmployeeList (the employee picker "Add Employee" and the list of Employee Details): the first 1000 employees ordered by code. type 1 / 2 = all, 3 = department name, 4 = costcenter code (type 5 = all,
    /// as the legacy). 404 when the company has no employee.
    /// </summary>
    [HttpGet("employees"), NoActivityLog]
    public async Task<IActionResult> Employees([FromQuery] int type = 1, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        var company = await CompanyAsync(ct);
        var list = await _scope.EmployeesAsync(Domain, company.CompanyCode, type, value, ct);
        return list is null ? NotFound(new { message = "Sorry, data is not available." }) : Ok(list.Select(e => new { code = e.Code, ename = e.Name, desig = e.Designation, dept = e.Department }));
    }

    /// <summary>
    /// Home.aspx GetEmployee (the code box of "Single Employee": type a code, see "code, name, designation"): 200 { employeeCode, employeeName, employeeDesignation } or 404 (the legacy page said "not found" and cleared
    /// the box). Any employee of the admin's company; no report flag (it is the picker).
    /// </summary>
    [HttpGet("employee/{code}")]
    public async Task<IActionResult> Employee(string code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 50) return Bad("Select an employee first.");
        var company = await CompanyAsync(ct);
        var d = await _reports.EmployeeDetailsAsync(Domain, company.CompanyCode, code, ct);
        return d is null ? NotFound(new { message = "not found" }) : Ok(new { employeeCode = d.EmployeeCode, employeeName = d.EmployeeName, employeeDesignation = d.EmployeeDesignation });
    }

    // ---- 2. Employee Details ---------------------------------------------------------------------------------------------------------------------------------
    public const string NoDetailsPermission = "Sorry, You have not enough permission to read details information.";

    /// <summary>
    /// EmployeeDetail1: the personal details of ONE employee of the admin's company (HTML). Report event EmployeeDetails (2): 403 <c>{message}</c> without CanRead (the legacy answered the message without a role row
    /// and an empty text with CanRead = false). "No data found." when the employee does not exist; the GIZ lines (Band = grade) when the admin's company is GIZ. The list of a scope for the pages is GET employees.
    /// </summary>
    [HttpGet("employee-details")]
    public async Task<IActionResult> EmployeeDetails([FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!await CanReadReportAsync(WebEventValue.EmployeeDetails, ct)) return StatusCode(403, new { message = NoDetailsPermission });
        var company = await CompanyAsync(ct);
        return Html(await _reports.AdminEmployeeDetailsAsync(Domain, company.CompanyCode, empCode, ct));
    }

    /// <summary>The same details as a tagged PDF. "No data found." answers 409 <c>{message}</c>.</summary>
    [HttpGet("employee-details.pdf")]
    public async Task<IActionResult> EmployeeDetailsFile([FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!await CanReadReportAsync(WebEventValue.EmployeeDetails, ct)) return StatusCode(403, new { message = NoDetailsPermission });
        var company = await CompanyAsync(ct);
        var d = await _reports.EmployeeDetailsAsync(Domain, company.CompanyCode, empCode, ct);
        if (d is null) return Conflict(new { message = MemberReportService.NoDetailsFound });
        return File(MemberReportService.EmployeeDetailsPdf(d, MemberReportService.IsGiz(company.CompanyCode)), "application/pdf", $"employee-details-{empCode}.pdf");
    }

    /// <summary>
    /// PrintEmployeeDetails ("Print"): the details of every employee of the scope in one page, each followed by a page break ("No data found." for an employee without a row). The legacy had NO report-flag check
    /// here (any admin could print); the flag is checked now. Legacy bug kept: scope 3, 4 and 5 fail with a SQL error (the clause used an alias the SP does not have); only scope 1 / 2 (all employees) works.
    /// </summary>
    [HttpGet("employee-details/print")]
    public async Task<IActionResult> EmployeeDetailsPrint([FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.EmployeeDetails, ct)) return StatusCode(403, new { message = NoDetailsPermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.PrintEmployeeCodesAsync(Domain, company.CompanyCode, type, value, ct);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        var html = new System.Text.StringBuilder();
        foreach (var code in codes ?? [])
        {
            var one = await _reports.AdminEmployeeDetailsAsync(Domain, company.CompanyCode, code, ct);
            html.Append("<div class=\"report-page\">").Append(one.Message ? $"<p class=\"report-message\">{one.Html}</p>" : one.Html).Append("</div>");
            html.Append("<div class=\"page-break\" style=\"page-break-before: always\"></div>");
        }
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    // ---- 3. Investment letter ---------------------------------------------------------------------------------------------------------------------------
    public const string NoInvestmentPermission = "Sorry, You have not enough permission to read investment data.";

    /// <summary>
    /// GetInvestmentLetterEmployeeList: the employees of a scope that have an investment letter for the income year (the page list, one page per employee). The legacy had no flag check here and failed with a
    /// NullReference when the list was empty; the report flag (event Investment, 6) is checked now and an empty list is a 404 <c>{message}</c>.
    /// </summary>
    [HttpGet("investment/employees"), NoActivityLog]
    public async Task<IActionResult> InvestmentEmployees([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.Investment, ct)) return StatusCode(403, new { message = NoInvestmentPermission });
        var company = await CompanyAsync(ct);
        var list = await _scope.InvestmentEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        return list is null ? NotFound(new { message = "Sorry, data is not available." })
            : Ok(list.Select(e => new { employeeCode = e.Code, employeeName = e.Name, designation = e.Designation, department = e.Department }));
    }

    /// <summary>
    /// InvestmentLetter1: the investment notification letter of ONE employee of the admin's company for an income year (HTML). Report event Investment (6): 403 <c>{message}</c> without CanRead. The company
    /// switch CanSeeInvestmentLetter is a member-page switch only; the admin page does not look at it.
    /// </summary>
    [HttpGet("investment")]
    public async Task<IActionResult> Investment([FromQuery] string incomeYear, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await CanReadReportAsync(WebEventValue.Investment, ct)) return StatusCode(403, new { message = NoInvestmentPermission });
        var company = await CompanyAsync(ct);
        var (data, message) = await _reports.InvestmentLetterAsync(Domain, company.CompanyCode, empCode, incomeYear, company.CanExcludingPF, ct);
        return Html(data is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(MemberReportService.InvestmentLetterHtml(data)));
    }

    /// <summary>The same letter as a tagged PDF in the legacy layout. The "not available" / "not applicable" messages answer 409 <c>{message}</c>.</summary>
    [HttpGet("investment.pdf")]
    public async Task<IActionResult> InvestmentFile([FromQuery] string incomeYear, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await CanReadReportAsync(WebEventValue.Investment, ct)) return StatusCode(403, new { message = NoInvestmentPermission });
        var company = await CompanyAsync(ct);
        var (data, message) = await _reports.InvestmentLetterAsync(Domain, company.CompanyCode, empCode, incomeYear, company.CanExcludingPF, ct);
        if (data is null) return Conflict(new { message });
        return File(InvestmentLetterPdf.Create(data), "application/pdf", $"investment-letter-{empCode}-{incomeYear}.pdf");
    }

    /// <summary>
    /// PrintInvestmentLetter ("Print"): the letters of every employee of the scope in one page, each followed by a page break; a letter that cannot be made is replaced by its message. The legacy had no flag
    /// check here; it is checked now. Empty answer (200, no content) when the scope has no employee.
    /// </summary>
    [HttpGet("investment/print")]
    public async Task<IActionResult> InvestmentPrint([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.Investment, ct)) return StatusCode(403, new { message = NoInvestmentPermission });
        var company = await CompanyAsync(ct);
        var people = await _scope.InvestmentEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        HttpContext.ActivityCount(people?.Count);      // L7: the employees of this print
        var html = new System.Text.StringBuilder();
        foreach (var e in people ?? [])
        {
            var (data, message) = await _reports.InvestmentLetterAsync(Domain, company.CompanyCode, e.Code, incomeYear, company.CanExcludingPF, ct);
            html.Append("<div class=\"report-page\">").Append(data is null ? $"<p class=\"report-message\">{System.Net.WebUtility.HtmlEncode(message ?? "")}</p>" : MemberReportService.InvestmentLetterHtml(data)).Append("</div>");
            html.Append("<div class=\"page-break\" style=\"page-break-before: always\"></div>");
        }
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    /// <summary>The "Print" of the investment letter as ONE PDF: a page per employee of the scope (a letter that cannot be made becomes a page with its message). 404 <c>{message}</c> without employees.</summary>
    [HttpGet("investment/print.pdf")]
    public async Task<IActionResult> InvestmentPrintFile([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.Investment, ct)) return StatusCode(403, new { message = NoInvestmentPermission });
        var company = await CompanyAsync(ct);
        var people = await _scope.InvestmentEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        HttpContext.ActivityCount(people?.Count);      // L7: the employees of this print
        if (people is null) return NotFound(new { message = "Sorry, data is not available." });
        var dom = Domain;
        return await ScopePdfAsync("investment-letter", WebEventValue.Investment, people, $"investment-letters-{incomeYear}.pdf",
            async (sp, item, token) => { var (data, message) = await sp.GetRequiredService<MemberReportService>().InvestmentLetterAsync(dom, company.CompanyCode, item.Code, incomeYear, company.CanExcludingPF, token); return new InvestmentLetterPage(data, message); },
            pages => InvestmentLetterPdf.CreateMany(pages), ct);
    }

    // ---- 5. Yearly tax computation ----------------------------------------------------------------------------------------------------------------------
    public const string NoTaxYearlyPermission = "Sorry, You have not enough permission to read yearly tax computation data.";

    /// <summary>
    /// GetYearlyTaxComputationEmployeeList: the employees of a scope with a salary row in the income year (one page per employee). The legacy had no flag check here; the report flag (event
    /// YearlyTaxComputation, 5) is checked now. Empty = 404 <c>{message}</c>.
    /// </summary>
    [HttpGet("tax-yearly/employees"), NoActivityLog]
    public async Task<IActionResult> TaxYearlyEmployees([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.YearlyTaxComputation, ct)) return StatusCode(403, new { message = NoTaxYearlyPermission });
        var company = await CompanyAsync(ct);
        var list = await _scope.YearlyTaxEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        return list is null ? NotFound(new { message = "Sorry, data is not available." }) : Ok(list.Select(e => new { employeeCode = e.Code, employeeName = e.Name }));
    }

    /// <summary>
    /// TaxComputationYearly1: the yearly tax computation of ONE employee of the admin's company (HTML). Report event YearlyTaxComputation (5): 403 <c>{message}</c> without CanRead. Income years from 2022 use the
    /// new builder, older years the "before 2022-2023" builder (only this page chooses; the list print always uses the new one).
    /// </summary>
    [HttpGet("tax-yearly")]
    public async Task<IActionResult> TaxYearly([FromQuery] string incomeYear, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await CanReadReportAsync(WebEventValue.YearlyTaxComputation, ct)) return StatusCode(403, new { message = NoTaxYearlyPermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.YearlyTaxAsync(Domain, company.CompanyCode, empCode, incomeYear, company.CurrentIncomeYear, MemberReportService.UsesNewYearlyBuilder(incomeYear), ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same report as a tagged PDF in the legacy look. The legacy messages answer 409 <c>{message}</c>.</summary>
    [HttpGet("tax-yearly.pdf")]
    public async Task<IActionResult> TaxYearlyFile([FromQuery] string incomeYear, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await CanReadReportAsync(WebEventValue.YearlyTaxComputation, ct)) return StatusCode(403, new { message = NoTaxYearlyPermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.YearlyTaxAsync(Domain, company.CompanyCode, empCode, incomeYear, company.CurrentIncomeYear, MemberReportService.UsesNewYearlyBuilder(incomeYear), ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"tax-computation-yearly-{empCode}-{incomeYear}.pdf");
    }

    /// <summary>
    /// PrintYearlyTaxComputation ("Print"): the computations of every employee of the scope in one page, each followed by a page break (ALWAYS the new builder); a computation that cannot be made is replaced by its
    /// message. The legacy had no flag check; it is checked now. Empty answer (200, no content) when the scope has no employee.
    /// </summary>
    [HttpGet("tax-yearly/print")]
    public async Task<IActionResult> TaxYearlyPrint([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.YearlyTaxComputation, ct)) return StatusCode(403, new { message = NoTaxYearlyPermission });
        var company = await CompanyAsync(ct);
        var people = await _scope.YearlyTaxEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        HttpContext.ActivityCount(people?.Count);      // L7: the employees of this print
        var html = new System.Text.StringBuilder();
        foreach (var e in people ?? [])
        {
            var doc = await _reports.YearlyTaxPageAsync(Domain, company.CompanyCode, e.Code, incomeYear, company.CurrentIncomeYear, newBuilder: true, ct);
            html.Append("<div class=\"report-page\">").Append(ReportDocumentHtml.Render(doc)).Append("</div>");
            html.Append("<div class=\"page-break\" style=\"page-break-before: always\"></div>");
        }
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    /// <summary>The "Print" of the yearly tax computation as ONE PDF: a page (or more) per employee of the scope. 404 <c>{message}</c> without employees.</summary>
    [HttpGet("tax-yearly/print.pdf")]
    public async Task<IActionResult> TaxYearlyPrintFile([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.YearlyTaxComputation, ct)) return StatusCode(403, new { message = NoTaxYearlyPermission });
        var company = await CompanyAsync(ct);
        var people = await _scope.YearlyTaxEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        HttpContext.ActivityCount(people?.Count);      // L7: the employees of this print
        if (people is null) return NotFound(new { message = "Sorry, data is not available." });
        var dom = Domain;
        return await ScopePdfAsync("tax-computation-yearly", WebEventValue.YearlyTaxComputation, people, $"tax-computation-yearly-{incomeYear}.pdf",
            (sp, item, token) => sp.GetRequiredService<MemberReportService>().YearlyTaxPageAsync(dom, company.CompanyCode, item.Code, incomeYear, company.CurrentIncomeYear, newBuilder: true, token),
            docs => ReportDocumentPdf.CreateMany(docs), ct);
    }

    // ---- 9. Other reports (the PDF files HR published) ------------------------------------------------------------------------------------------------------
    /// <summary>
    /// PDFReport1 / GetPdfList(empCode): the PDF files published for ONE employee of the admin's company (the "Others  Reports" window). Report event Pdf (9, action name "PDF Report"): 403 <c>{message}</c> without
    /// CanRead (the legacy answered null = nothing). No file = 404 "Data not available ." (the legacy admin text has a space before the full stop). A list of <c>{ id, description, createdDate, fileName }</c>.
    /// </summary>
    [HttpGet("pdfs"), NoActivityLog]
    public async Task<IActionResult> Pdfs([FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!await CanReadReportAsync(WebEventValue.Pdf, ct)) return StatusCode(403, new { message = MemberReportService.NoPdfPermission });
        var company = await CompanyAsync(ct);
        var list = await _reports.PdfListAsync(Domain, company.CompanyCode, empCode, ct);
        return list is null ? NotFound(new { message = MemberReportService.PdfNotAvailableAdmin })
            : Ok(list.Select(p => new { id = p.Id, description = p.Description, createdDate = MemberReportService.PdfDate(p.EditedDate), fileName = MemberReportService.PdfLinkText(p.PdfUrl) }));
    }

    /// <summary>The file of a published PDF of the admin's company (the legacy link opened a public URL; now the caller is checked). 404 <c>{message}</c> when there is none or the file is not in the PDF folder.</summary>
    [HttpGet("pdfs/{id:int}/file")]
    public async Task<IActionResult> PdfFile(int id, CancellationToken ct)
    {
        if (!await CanReadReportAsync(WebEventValue.Pdf, ct)) return StatusCode(403, new { message = MemberReportService.NoPdfPermission });
        var company = await CompanyAsync(ct);
        var row = await _reports.PdfRowAsync(Domain, company.CompanyCode, id, null, ct);
        var file = row is null ? null : MemberReportService.ResolvePdfFile(_reports.PdfFolder(_env.ContentRootPath), row.PdfUrl);
        if (file is null) return NotFound(new { message = MemberReportService.PdfFileMissing });
        return PhysicalFile(file, "application/pdf", Path.GetFileName(file));
    }

    // ---- 8. Cost to the company (reimbursement of expense claims) -----------------------------------------------------------------------------------------------
    public const string NoCostPermission = "Sorry, You have not enough permission to read cost to the company  data.";

    /// <summary>
    /// GetCosttotheCompanyEmployeeList: the employees of a scope with a reimbursement in the month (one page per employee). The legacy had no flag check here; the report flag is checked now — the event is the legacy
    /// CosttotheCompany constant (3), the SAME number as the monthly tax computation. Nobody = 404 <c>{message}</c>.
    /// </summary>
    [HttpGet("cost-to-the-company/employees"), NoActivityLog]
    public async Task<IActionResult> CostEmployees([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.CosttotheCompany, ct)) return StatusCode(403, new { message = NoCostPermission });
        var company = await CompanyAsync(ct);
        var list = await _scope.CostToTheCompanyEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, month, ct);
        return list is null ? NotFound(new { message = "Sorry, data is not available." }) : Ok(list.Select(code => new { employeeCode = code }));
    }

    /// <summary>CosttotheCompany1: the reimbursement report of ONE employee of the admin's company (HTML). Report event CosttotheCompany (3): 403 <c>{message}</c> without CanRead. No month gate.</summary>
    [HttpGet("cost-to-the-company")]
    public async Task<IActionResult> CostToTheCompany([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await CanReadReportAsync(WebEventValue.CosttotheCompany, ct)) return StatusCode(403, new { message = NoCostPermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.CostToTheCompanyAsync(Domain, company.CompanyCode, empCode, incomeYear, month, LogoUrl(company), LogoBytes(company), ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same report as a tagged PDF in the legacy look. "sorry" answers 409 <c>{message}</c>.</summary>
    [HttpGet("cost-to-the-company.pdf")]
    public async Task<IActionResult> CostToTheCompanyFile([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await CanReadReportAsync(WebEventValue.CosttotheCompany, ct)) return StatusCode(403, new { message = NoCostPermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.CostToTheCompanyAsync(Domain, company.CompanyCode, empCode, incomeYear, month, LogoUrl(company), LogoBytes(company), ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"cost-to-the-company-{empCode}-{incomeYear}-{month:00}.pdf");
    }

    /// <summary>
    /// PrintCosttotheCompany ("Print"): the reports of every employee of the scope in one page, each followed by a page break; a report that cannot be made is replaced by its answer. The legacy had no flag check; it
    /// is checked now. Empty answer (200, no content) when nobody has data.
    /// </summary>
    [HttpGet("cost-to-the-company/print")]
    public async Task<IActionResult> CostToTheCompanyPrint([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.CosttotheCompany, ct)) return StatusCode(403, new { message = NoCostPermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.CostToTheCompanyEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, month, ct);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        var url = LogoUrl(company);
        var bytes = LogoBytes(company);
        var html = new System.Text.StringBuilder();
        foreach (var code in codes ?? [])
        {
            var doc = await _reports.CostToTheCompanyPageAsync(Domain, company.CompanyCode, code, incomeYear, month, url, bytes, ct);
            html.Append("<div class=\"report-page\">").Append(ReportDocumentHtml.Render(doc)).Append("</div>");
            html.Append("<div class=\"page-break\" style=\"page-break-before: always\"></div>");
        }
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    /// <summary>The "Print" of the reimbursement report as ONE PDF: a page (or more) per employee of the scope. 404 <c>{message}</c> without employees.</summary>
    [HttpGet("cost-to-the-company/print.pdf")]
    public async Task<IActionResult> CostToTheCompanyPrintFile([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.CosttotheCompany, ct)) return StatusCode(403, new { message = NoCostPermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.CostToTheCompanyEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, month, ct);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        if (codes is null) return NotFound(new { message = "Sorry, data is not available." });
        var url = LogoUrl(company);
        var bytes = LogoBytes(company);
        var dom = Domain;
        return await ScopePdfAsync("cost-to-the-company", WebEventValue.CosttotheCompany, codes, $"cost-to-the-company-{incomeYear}-{month:00}.pdf",
            (sp, item, token) => sp.GetRequiredService<MemberReportService>().CostToTheCompanyPageAsync(dom, company.CompanyCode, item, incomeYear, month, url, bytes, token),
            docs => ReportDocumentPdf.CreateMany(docs), ct);
    }

    // ---- 7. PF certificate ------------------------------------------------------------------------------------------------------------------------------------
    public const string NoPfPermission = "Sorry, You have not enough permission to read Porfident Fund data.";
    private static readonly Regex PfYearPattern = new(@"^\d{4}(-\d{4})?$", RegexOptions.Compiled);

    private static string? PfInputProblem(string? pfYear, int month) =>
        string.IsNullOrEmpty(pfYear) || !PfYearPattern.IsMatch(pfYear) ? "PF year must look like 2012-2013 or 2015."
        : month is < 1 or > 12 ? "Month must be a number from 1 to 12." : null;

    /// <summary>The employees of the scope for the statement (PFReportEmployeeList / the list of PrintPFReportEmployeeList): null when the company has no such PF year or nobody has salary data in the period.</summary>
    private async Task<List<EmployeeBrief>?> PfScopeAsync(CompanyInformationModel company, string pfYear, int month, int type, string? value, CancellationToken ct)
    {
        var year = await _reports.PfYearAsync(Domain, company.CompanyCode, pfYear, ct);
        if (year is null) return null;                                                                       // the legacy list failed inside its try and answered null
        var period = MemberReportService.PfPeriodOf(pfYear, month, year.StartMonth);
        var people = await _scope.PfEmployeesAsync(Domain, company.CompanyCode, type, value, period.StartMonth, period.EndMonth, ct);
        HttpContext.ActivityCount(people?.Count);      // L7: the employees of the PF list / print
        return people;
    }

    /// <summary>
    /// PFReportEmployeeList: the employees of a scope with salary data in the PF period (one page per employee). The legacy had no flag check here; the report flag (event PfCertificate, 7) is checked now.
    /// Nobody = 404 <c>{message}</c>.
    /// </summary>
    [HttpGet("pf-certificate/employees"), NoActivityLog]
    public async Task<IActionResult> PfCertificateEmployees([FromQuery] string pfYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (PfInputProblem(pfYear, month) is { } bad) return Bad(bad);
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.PfCertificate, ct)) return StatusCode(403, new { message = NoPfPermission });
        var list = await PfScopeAsync(await CompanyAsync(ct), pfYear, month, type, value, ct);
        return list is null ? NotFound(new { message = "Sorry, data is not available." }) : Ok(list.Select(e => new { employeeCode = e.Code, employeeName = e.Name }));
    }

    /// <summary>EmployeePFCertificate1: the PF statement of ONE employee of the admin's company (HTML). Report event PfCertificate (7): 403 <c>{message}</c> without CanRead.</summary>
    [HttpGet("pf-certificate")]
    public async Task<IActionResult> PfCertificate([FromQuery] string pfYear, [FromQuery] int month, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (PfInputProblem(pfYear, month) is { } bad) return Bad(bad);
        if (!await CanReadReportAsync(WebEventValue.PfCertificate, ct)) return StatusCode(403, new { message = NoPfPermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.PfCertificateAsync(Domain, company.CompanyCode, company.CompanyName, empCode, pfYear, month, LogoUrl(company), LogoBytes(company), ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same statement as a tagged PDF in the legacy look. The legacy messages answer 409 <c>{message}</c>.</summary>
    [HttpGet("pf-certificate.pdf")]
    public async Task<IActionResult> PfCertificateFile([FromQuery] string pfYear, [FromQuery] int month, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (PfInputProblem(pfYear, month) is { } bad) return Bad(bad);
        if (!await CanReadReportAsync(WebEventValue.PfCertificate, ct)) return StatusCode(403, new { message = NoPfPermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.PfCertificateAsync(Domain, company.CompanyCode, company.CompanyName, empCode, pfYear, month, LogoUrl(company), LogoBytes(company), ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"pf-certificate-{empCode}-{pfYear}-{month:00}.pdf");
    }

    /// <summary>
    /// PrintPFReportEmployeeList ("Print"): the statements of every employee of the scope in one page, each followed by a page break; a statement that cannot be made is replaced by its message. The legacy had no
    /// flag check; it is checked now. Empty answer (200, no content) when nobody has data.
    /// </summary>
    [HttpGet("pf-certificate/print")]
    public async Task<IActionResult> PfCertificatePrint([FromQuery] string pfYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (PfInputProblem(pfYear, month) is { } bad) return Bad(bad);
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.PfCertificate, ct)) return StatusCode(403, new { message = NoPfPermission });
        var company = await CompanyAsync(ct);
        var people = await PfScopeAsync(company, pfYear, month, type, value, ct);
        var url = LogoUrl(company);
        var bytes = LogoBytes(company);
        var html = new System.Text.StringBuilder();
        foreach (var e in people ?? [])
        {
            var doc = await _reports.PfCertificatePageAsync(Domain, company.CompanyCode, company.CompanyName, e.Code, pfYear, month, url, bytes, ct);
            html.Append("<div class=\"report-page\">").Append(ReportDocumentHtml.Render(doc)).Append("</div>");
            html.Append("<div class=\"page-break\" style=\"page-break-before: always\"></div>");
        }
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    /// <summary>The "Print" of the PF certificate as ONE PDF: a page (or more) per employee of the scope. 404 <c>{message}</c> without employees.</summary>
    [HttpGet("pf-certificate/print.pdf")]
    public async Task<IActionResult> PfCertificatePrintFile([FromQuery] string pfYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (PfInputProblem(pfYear, month) is { } bad) return Bad(bad);
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.PfCertificate, ct)) return StatusCode(403, new { message = NoPfPermission });
        var company = await CompanyAsync(ct);
        var people = await PfScopeAsync(company, pfYear, month, type, value, ct);
        if (people is null) return NotFound(new { message = "Sorry, data is not available." });
        var url = LogoUrl(company);
        var bytes = LogoBytes(company);
        var dom = Domain;
        return await ScopePdfAsync("pf-certificate", WebEventValue.PfCertificate, people, $"pf-certificates-{pfYear}-{month:00}.pdf",
            (sp, item, token) => sp.GetRequiredService<MemberReportService>().PfCertificatePageAsync(dom, company.CompanyCode, company.CompanyName, item.Code, pfYear, month, url, bytes, token),
            docs => ReportDocumentPdf.CreateMany(docs), ct);
    }

    // ---- 6. Salary certificate ------------------------------------------------------------------------------------------------------------------------------
    public const string NoSalaryCertificatePermission = "Sorry, You have not enough permission to read salary certificate data.";

    /// <summary>
    /// GetSalaryCertificateEmployeeList: the employees of a scope that have a certificate for the income year (one page per employee). The legacy had no flag check here; the report flag (event SalaryCertificate, 6)
    /// is checked now. The legacy list lacked its first employee (a bug, fixed: see <c>SalaryCertificateEmployeesAsync</c>). No employee = 404 <c>{message}</c>.
    /// </summary>
    [HttpGet("salary-certificate/employees"), NoActivityLog]
    public async Task<IActionResult> SalaryCertificateEmployees([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.SalaryCertificate, ct)) return StatusCode(403, new { message = NoSalaryCertificatePermission });
        var company = await CompanyAsync(ct);
        var list = await _scope.SalaryCertificateEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        return list is null or { Count: 0 } ? NotFound(new { message = "Sorry, data is not available." }) : Ok(list.Select(code => new { employeeCode = code }));
    }

    /// <summary>SalaryCertificate1: the salary certificate of ONE employee of the admin's company (HTML). Report event SalaryCertificate (6): 403 <c>{message}</c> without CanRead.</summary>
    [HttpGet("salary-certificate")]
    public async Task<IActionResult> SalaryCertificate([FromQuery] string incomeYear, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await CanReadReportAsync(WebEventValue.SalaryCertificate, ct)) return StatusCode(403, new { message = NoSalaryCertificatePermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.SalaryCertificateAsync(Domain, company.CompanyCode, empCode, incomeYear, ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same certificate as a tagged PDF in the legacy look. "Not available" answers 409 <c>{message}</c>.</summary>
    [HttpGet("salary-certificate.pdf")]
    public async Task<IActionResult> SalaryCertificateFile([FromQuery] string incomeYear, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await CanReadReportAsync(WebEventValue.SalaryCertificate, ct)) return StatusCode(403, new { message = NoSalaryCertificatePermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.SalaryCertificateAsync(Domain, company.CompanyCode, empCode, incomeYear, ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"salary-certificate-{empCode}-{incomeYear}.pdf");
    }

    /// <summary>
    /// PrintSalaryCertificate ("Print"): the certificates of every employee of the scope in one page, each followed by a page break (the same people as the list; the legacy missed the first employee, fixed).
    /// The legacy had no flag check; it is checked now. Empty answer (200, no content) when the scope has nobody.
    /// </summary>
    [HttpGet("salary-certificate/print")]
    public async Task<IActionResult> SalaryCertificatePrint([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.SalaryCertificate, ct)) return StatusCode(403, new { message = NoSalaryCertificatePermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.SalaryCertificateEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        var html = new System.Text.StringBuilder();
        foreach (var code in codes ?? [])
        {
            var doc = await _reports.SalaryCertificatePageAsync(Domain, company.CompanyCode, code, incomeYear, ct);
            html.Append("<div class=\"report-page\">").Append(ReportDocumentHtml.Render(doc)).Append("</div>");
            html.Append("<div class=\"page-break\" style=\"page-break-before: always\"></div>");
        }
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    /// <summary>The "Print" of the salary certificate as ONE PDF: a page (or more) per employee of the scope. 404 <c>{message}</c> without employees.</summary>
    [HttpGet("salary-certificate/print.pdf")]
    public async Task<IActionResult> SalaryCertificatePrintFile([FromQuery] string incomeYear, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.SalaryCertificate, ct)) return StatusCode(403, new { message = NoSalaryCertificatePermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.SalaryCertificateEmployeesAsync(Domain, company.CompanyCode, type, value, incomeYear, ct);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        if (codes is null or { Count: 0 }) return NotFound(new { message = "Sorry, data is not available." });
        var dom = Domain;
        return await ScopePdfAsync("salary-certificate", WebEventValue.SalaryCertificate, codes, $"salary-certificates-{incomeYear}.pdf",
            (sp, item, token) => sp.GetRequiredService<MemberReportService>().SalaryCertificatePageAsync(dom, company.CompanyCode, item, incomeYear, token),
            docs => ReportDocumentPdf.CreateMany(docs), ct);
    }

    // ---- 4. Monthly tax computation -----------------------------------------------------------------------------------------------------------------------
    public const string NoTaxMonthlyPermission = "Sorry, You have not enough permission to read monthly tax computation data.";

    private string NoSalaryData(string incomeYear, int month) =>
        "Sorry, Salary data for the month of " + MemberReportService.MonthName(month) + "," + MemberReportService.CalculationYear(incomeYear, month) + "  for the income year " + incomeYear + " is not available in the system.";

    /// <summary>
    /// The list of the monthly tax computation page: the legacy button calls the same WebMethod as the payslip (PayrollReportEmployeeList), so the flag of the PAYSLIP event decides. 404 <c>{message}</c> when nobody
    /// has salary data in the month.
    /// </summary>
    [HttpGet("tax-monthly/employees"), NoActivityLog]
    public Task<IActionResult> TaxMonthlyEmployees([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default) =>
        PayslipEmployees(incomeYear, month, type, value, ct);

    /// <summary>
    /// MonthlyTaxComputation1: the monthly tax computation of ONE employee of the admin's company (HTML). Report event MonthlyTaxComputation (3): 403 <c>{message}</c> without CanRead. As the legacy builder with
    /// isMember = false: the unapproved current month IS shown; the number-of-months limit still applies.
    /// </summary>
    [HttpGet("tax-monthly")]
    public async Task<IActionResult> TaxMonthly([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await CanReadReportAsync(WebEventValue.MonthlyTaxComputation, ct)) return StatusCode(403, new { message = NoTaxMonthlyPermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.MonthlyTaxAsync(new MemberContext(Domain, company.CompanyCode, empCode, ProfileId), company, incomeYear, month, ct, admin: true);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same report as a tagged PDF in the legacy look. The legacy messages answer 409 <c>{message}</c>.</summary>
    [HttpGet("tax-monthly.pdf")]
    public async Task<IActionResult> TaxMonthlyFile([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await CanReadReportAsync(WebEventValue.MonthlyTaxComputation, ct)) return StatusCode(403, new { message = NoTaxMonthlyPermission });
        var company = await CompanyAsync(ct);
        var (doc, message) = await _reports.MonthlyTaxAsync(new MemberContext(Domain, company.CompanyCode, empCode, ProfileId), company, incomeYear, month, ct, admin: true);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"tax-computation-monthly-{empCode}-{incomeYear}-{month:00}.pdf");
    }

    /// <summary>
    /// PrintTaxComputationMonthly ("Print"): the computations of every employee of the scope in one page, each followed by a page break. Legacy quirks kept: the flag checked is the PAYSLIP one (event 1), the
    /// people are those of the payslip print (user_MonthlySalaryItemEmployee), and scope 5 (category) is not known to this WebMethod = ALL employees. A computation that cannot be made is replaced by its message.
    /// Empty answer (200, no content) when nobody has salary data.
    /// </summary>
    [HttpGet("tax-monthly/print")]
    public async Task<IActionResult> TaxMonthlyPrint([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPayrollPermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.MonthlyEmployeeCodesAsync(Domain, company.CompanyCode, type, value, incomeYear, month, ct, categoryColumn: null);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        var html = new System.Text.StringBuilder();
        foreach (var code in codes ?? [])
        {
            var doc = await _reports.MonthlyTaxPageAsync(new MemberContext(Domain, company.CompanyCode, code, ProfileId), company, incomeYear, month, ct, admin: true);
            html.Append("<div class=\"report-page\">").Append(ReportDocumentHtml.Render(doc)).Append("</div>");
            html.Append("<div class=\"page-break\" style=\"page-break-before: always\"></div>");
        }
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    /// <summary>The "Print" of the monthly tax computation as ONE PDF: a page (or more) per employee of the scope. 404 <c>{message}</c> without employees.</summary>
    [HttpGet("tax-monthly/print.pdf")]
    public async Task<IActionResult> TaxMonthlyPrintFile([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPayrollPermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.MonthlyEmployeeCodesAsync(Domain, company.CompanyCode, type, value, incomeYear, month, ct, categoryColumn: null);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        if (codes is null) return NotFound(new { message = NoSalaryData(incomeYear, month) });
        var (dom, pid) = (Domain, ProfileId);
        return await ScopePdfAsync("tax-computation-monthly", WebEventValue.Payslip, codes, $"tax-computation-monthly-{incomeYear}-{month:00}.pdf",
            (sp, item, token) => sp.GetRequiredService<MemberReportService>().MonthlyTaxPageAsync(new MemberContext(dom, company.CompanyCode, item, pid), company, incomeYear, month, token, admin: true),
            docs => ReportDocumentPdf.CreateMany(docs), ct);
    }

    // ---- 1. Payslip ---------------------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// PayrollReportEmployeeList: the employees of a scope that have salary in the month (the page's list, one page per employee); the legacy checked the role flag and answered null without it. 404 with the legacy
    /// "Sorry, Salary data for the month of ..." text when nobody has data.
    /// </summary>
    [HttpGet("payslip/employees"), NoActivityLog]
    public async Task<IActionResult> PayslipEmployees([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPayrollPermission });
        var company = await CompanyAsync(ct);
        var year = MemberReportService.CalculationYear(incomeYear, month);
        var list = await _scope.PayslipEmployeesAsync(Domain, company.CompanyCode, type, value, month, year, ct);
        return list is null
            ? NotFound(new { message = "Sorry, Salary data for the month of " + MemberReportService.MonthName(month) + "," + year + "  for the income year " + incomeYear + " is not available in the system." })
            : Ok(list.Select(x => new { employeeCode = x.Code, employeeName = x.Name, designation = x.Designation, department = x.Department, costcenterCode = x.CostCenterCode, monthName = x.MonthName, calculationYear = x.CalculationYear, currency = x.Currency, payDate = x.PayDate }));
    }

    /// <summary>
    /// PaySlipReport1: the payslip of ONE employee of the company (empCode) for a month. Differences from the member payslip, as in the legacy builder with isMember = false: the unapproved current month IS shown
    /// (no "awaiting for final approval" message), the header says CONFIDENTIAL; the number-of-months limit still applies.
    /// </summary>
    [HttpGet("payslip")]
    public async Task<IActionResult> Payslip([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await CanReadReportAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPayrollPermission });
        var company = await CompanyAsync(ct);
        var who = new MemberContext(Domain, company.CompanyCode, empCode, ProfileId);
        return Html(await _reports.PayslipAsync(who, company, incomeYear, month, LogoUrl(company), ct, admin: true));
    }

    /// <summary>The same payslip as a tagged PDF (QuestPDF, PDF/UA). The legacy messages (more months back than allowed, no salary data) answer 409 <c>{message}</c>.</summary>
    [HttpGet("payslip.pdf")]
    public async Task<IActionResult> PayslipFile([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] string empCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(empCode) || empCode.Length > 50) return Bad("Select an employee first.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await CanReadReportAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPayrollPermission });
        var company = await CompanyAsync(ct);
        var who = new MemberContext(Domain, company.CompanyCode, empCode, ProfileId);
        var (data, message) = await _reports.PayslipDataAsync(who, company, incomeYear, month, ct, admin: true);
        if (data is null) return Conflict(new { message });
        return File(PayslipPdf.Create(data, LogoBytes(company), admin: true), "application/pdf", $"payslip-{empCode}-{data.Year}-{month:00}.pdf");
    }

    /// <summary>
    /// PrintPayrollReportEmployeeList (the "Print" button): the payslips of every employee of the scope in ONE page, each followed by a page break. Empty (200, no content) when there are no employees — the legacy
    /// answered an empty string. A payslip that cannot be shown is replaced by its message, as the legacy.
    /// </summary>
    [HttpGet("payslip/print")]
    public async Task<IActionResult> PayslipPrint([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPayrollPermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.MonthlyEmployeeCodesAsync(Domain, company.CompanyCode, type, value, incomeYear, month, ct);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        var html = new System.Text.StringBuilder();
        foreach (var code in codes ?? [])
        {
            var who = new MemberContext(Domain, company.CompanyCode, code, ProfileId);
            var one = await _reports.PayslipAsync(who, company, incomeYear, month, LogoUrl(company), ct, admin: true);
            html.Append("<div class=\"report-page\">").Append(one.Message ? $"<p class=\"report-message\">{one.Html}</p>" : one.Html).Append("</div>");
            html.Append("<div class=\"page-break\" style=\"page-break-before: always\"></div>");
        }
        return Content(html.ToString(), "text/html; charset=utf-8");
    }

    /// <summary>
    /// The "Print" of the payslip as ONE PDF in the legacy layout: a page per employee of the scope (the same people and order as <c>payslip/print</c>); a payslip that cannot be shown becomes a page with its message.
    /// 404 <c>{message}</c> when the scope has no employee with salary in the month.
    /// </summary>
    [HttpGet("payslip/print.pdf")]
    public async Task<IActionResult> PayslipPrintFile([FromQuery] string incomeYear, [FromQuery] int month, [FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPayrollPermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.MonthlyEmployeeCodesAsync(Domain, company.CompanyCode, type, value, incomeYear, month, ct);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        if (codes is null) return NotFound(new { message = "Sorry, Salary data for the month of " + MemberReportService.MonthName(month) + "," + MemberReportService.CalculationYear(incomeYear, month) + "  for the income year " + incomeYear + " is not available in the system." });
        var (dom, pid) = (Domain, ProfileId);
        var logo = LogoBytes(company);
        return await ScopePdfAsync("payslip", WebEventValue.Payslip, codes, $"payslips-{incomeYear}-{month:00}.pdf",
            async (sp, item, token) => { var (data, message) = await sp.GetRequiredService<MemberReportService>().PayslipDataAsync(new MemberContext(dom, company.CompanyCode, item, pid), company, incomeYear, month, token, admin: true); return new PayslipPage(data, message); },
            pages => PayslipPdf.CreateMany(pages, logo, admin: true), ct);
    }

    /// <summary>
    /// The "Print" of Employee Details as ONE PDF in the legacy layout (a page per employee, "No data found." for an employee without a row). Same scope rules and the same legacy bug as <c>employee-details/print</c>
    /// (scope 3, 4, 5 fail with the SQL error). 404 <c>{message}</c> when there is no employee.
    /// </summary>
    [HttpGet("employee-details/print.pdf")]
    public async Task<IActionResult> EmployeeDetailsPrintFile([FromQuery] int type = 2, [FromQuery] string? value = null, CancellationToken ct = default)
    {
        if (ScopeProblem(type, value) is { } problem) return Bad(problem);
        if (!await CanReadReportAsync(WebEventValue.EmployeeDetails, ct)) return StatusCode(403, new { message = NoDetailsPermission });
        var company = await CompanyAsync(ct);
        var codes = await _scope.PrintEmployeeCodesAsync(Domain, company.CompanyCode, type, value, ct);
        HttpContext.ActivityCount(codes?.Count);      // L7: the employees of this print
        if (codes is null) return NotFound(new { message = "Sorry, data is not available." });
        var dom = Domain;
        return await ScopePdfAsync("employee-details", WebEventValue.EmployeeDetails, codes, "employee-details.pdf",
            (sp, item, token) => sp.GetRequiredService<MemberReportService>().EmployeeDetailsAsync(dom, company.CompanyCode, item, token),
            people => MemberReportService.EmployeeDetailsPdf(people, MemberReportService.IsGiz(company.CompanyCode)), ct);
    }
}
