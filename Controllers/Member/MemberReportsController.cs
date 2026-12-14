using System.Security.Claims;
using System.Text.RegularExpressions;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Member;

/// <summary>
/// Step 7: the reports of the member (employee) portal — the buttons of the member home page. A member reads only his / her own data: the company, the database and the employee code come from the
/// token (the legacy took them from Session["CurrentMemberUser"]), never from the request. Every report answers HTML (<c>text/html</c>), as the legacy WebMethods did; a message such as "payroll process
/// is awaiting for final approval" is a short paragraph in the same place.
/// A report needs the CanRead flag of the ROLE "member" for its web event (the legacy checked that role whatever roles the user has): 403 otherwise.
/// </summary>
[ApiController]
[Route("api/member/reports")]
[LogDataAccess]      // L7: the member opening their own reports is logged; home and the PDF list are [NoActivityLog]
[Authorize]
public partial class MemberReportsController : ControllerBase, IActionFilter
{
    public const string NoPermission = "Sorry, You have not enough permission to read payroll data.";
    public const string NoDetailsPermission = "Sorry, You have not enough permission to read details info.";
    private static readonly Regex IncomeYearPattern = new(@"^\d{4}-\d{4}$", RegexOptions.Compiled);

    private readonly MemberReportService _reports;
    private readonly ReportFoundationService _foundation;
    private readonly IWebHostEnvironment _env;
    public MemberReportsController(MemberReportService reports, ReportFoundationService foundation, IWebHostEnvironment env) { _reports = reports; _foundation = foundation; _env = env; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Member) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private MemberContext? Who()
    {
        var domain = User.FindFirstValue("domain");
        var company = User.FindFirstValue("companyCode");
        var employee = User.FindFirstValue("employeeId");
        if (string.IsNullOrEmpty(domain) || string.IsNullOrEmpty(company) || string.IsNullOrEmpty(employee)) return null;
        return new MemberContext(domain, company, employee, int.TryParse(User.FindFirstValue("companyProfileId"), out var id) ? id : 0);
    }

    private async Task<CompanyInformationModel> CompanyAsync(MemberContext who, CancellationToken ct) =>
        await _foundation.GetCompanyAsync(who.Domain, who.CompanyCode, who.CompanyProfileId, ct) ?? throw new InvalidOperationException("Company not found.");

    /// <summary>The company logo as an absolute address (the legacy: the site address + "~/" + LogoImagePath).</summary>
    private string LogoUrl(CompanyInformationModel company) => $"{Request.Scheme}://{Request.Host}/{company.LogoImagePath}";

    private IActionResult Html(MemberReportResult result) =>
        Content(result.Message ? $"<p class=\"report-message\">{result.Html}</p>" : result.Html, "text/html; charset=utf-8");

    private IActionResult Bad(string message) => BadRequest(new { message });

    private static bool ValidIncomeYear(string? y) => y is not null && IncomeYearPattern.IsMatch(y);

    /// <summary>
    /// PaySlipReport2: the payslip of one month. incomeYear "2015-2016", month 1 – 12 (the page's month list: January = 1). Report event: Payslip (1). The answer is the payslip, or one of the legacy
    /// messages (awaiting final approval / more months back than allowed / no salary data for the month).
    /// </summary>
    [HttpGet("payslip")]
    public async Task<IActionResult> Payslip([FromQuery] string incomeYear, [FromQuery] int month, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPermission });
        var company = await CompanyAsync(who, ct);
        return Html(await _reports.PayslipAsync(who, company, incomeYear, month, LogoUrl(company), ct));
    }

    // ---- the home page --------------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// REmployeeUI Page_Load + GetMemberReportAccess: what the member home page needs when it opens — the Income Year list (<c>incomeYears</c>), the Month list (<c>months</c> {value, text}) and the month it
    /// starts on (<c>defaultMonth</c>), the PF Year list (<c>pfYears</c>), which report buttons are shown (<c>access</c>: the company switches; two GIZ employees lose the tax computations and the investment
    /// letter) and the company notification for a member without a valid mobile number (<c>notification</c>, or null). The legacy page was for the roles "member" and "Manager" only (403 otherwise).
    /// </summary>
    [HttpGet("home"), NoActivityLog]
    public async Task<IActionResult> Home(CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!User.FindAll("role").Any(r => r.Value.Equals("member", StringComparison.OrdinalIgnoreCase) || r.Value.Equals("Manager", StringComparison.OrdinalIgnoreCase)))
            return StatusCode(403, new { message = "Only a member can open this page." });
        var company = await CompanyAsync(who, ct);
        return Ok(await _reports.MemberHomeAsync(who, company, ct));
    }

    // ---- 7.4 yearly tax computation ------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// TaxComputationYearly2: the yearly income tax computation of the signed-in member for an income year (HTML). Report event YearlyTaxComputation (5) of the role "member": 403 <c>{message}</c> without CanRead;
    /// then the company switch CanSeeTaxComputationYearly (off for two GIZ employees): 403 with the "You don't have access ..." text. The member page ALWAYS uses the builder of 2022 on (whatever the year).
    /// "Not yet activated" (the current income year before June is processed) / "not available" are short paragraphs.
    /// </summary>
    [HttpGet("tax-computation/yearly")]
    public async Task<IActionResult> TaxYearly([FromQuery] string incomeYear, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.YearlyTaxComputation, ct)) return StatusCode(403, new { message = MemberReportService.NoTaxYearlyPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).TaxComputationYearly) return StatusCode(403, new { message = MemberReportService.NoTaxYearlyAccess });
        var (doc, message) = await _reports.YearlyTaxAsync(who.Domain, company.CompanyCode, who.EmployeeCode, incomeYear, company.CurrentIncomeYear, newBuilder: true, ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same report as a tagged PDF in the legacy look. The two messages answer 409 <c>{message}</c>.</summary>
    [HttpGet("tax-computation/yearly.pdf")]
    public async Task<IActionResult> TaxYearlyFile([FromQuery] string incomeYear, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.YearlyTaxComputation, ct)) return StatusCode(403, new { message = MemberReportService.NoTaxYearlyPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).TaxComputationYearly) return StatusCode(403, new { message = MemberReportService.NoTaxYearlyAccess });
        var (doc, message) = await _reports.YearlyTaxAsync(who.Domain, company.CompanyCode, who.EmployeeCode, incomeYear, company.CurrentIncomeYear, newBuilder: true, ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"tax-computation-yearly-{incomeYear}.pdf");
    }

    // ---- 7.5 monthly tax computation ------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// MonthlyTaxComputation2: the income tax computation of one month of the signed-in member (HTML). Report event MonthlyTaxComputation (3) of the role "member": 403 <c>{message}</c> without CanRead; then the
    /// company switch CanSeeTaxComputationMonthly (off for two GIZ employees): 403 with the "You don't have access ..." text. The messages "awaiting for final approval" (the company's current month), "Data can
    /// not be viewed more than N months." and "not available in the system" are short paragraphs.
    /// </summary>
    [HttpGet("tax-computation/monthly")]
    public async Task<IActionResult> TaxMonthly([FromQuery] string incomeYear, [FromQuery] int month, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.MonthlyTaxComputation, ct)) return StatusCode(403, new { message = MemberReportService.NoTaxMonthlyPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).TaxComputationMonthly) return StatusCode(403, new { message = MemberReportService.NoTaxMonthlyAccess });
        var (doc, message) = await _reports.MonthlyTaxAsync(who, company, incomeYear, month, ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same report as a tagged PDF in the legacy look. The legacy messages answer 409 <c>{message}</c>.</summary>
    [HttpGet("tax-computation/monthly.pdf")]
    public async Task<IActionResult> TaxMonthlyFile([FromQuery] string incomeYear, [FromQuery] int month, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.MonthlyTaxComputation, ct)) return StatusCode(403, new { message = MemberReportService.NoTaxMonthlyPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).TaxComputationMonthly) return StatusCode(403, new { message = MemberReportService.NoTaxMonthlyAccess });
        var (doc, message) = await _reports.MonthlyTaxAsync(who, company, incomeYear, month, ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"tax-computation-monthly-{incomeYear}-{month:00}.pdf");
    }

    // ---- 7.6 salary certificate -----------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// SalaryCertificate2: the salary certificate ("Certificate of Deduction of Tax against Salary") of the signed-in member for an income year (HTML). Report event SalaryCertificate (6) of the role "member": 403
    /// <c>{message}</c> without CanRead; then the company switch CanSeeSalaryCertificate: 403 with the "You don't have access ..." text. "Not available in the system" is a short paragraph.
    /// </summary>
    [HttpGet("salary-certificate")]
    public async Task<IActionResult> SalaryCertificate([FromQuery] string incomeYear, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.SalaryCertificate, ct)) return StatusCode(403, new { message = MemberReportService.NoSalaryCertificatePermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).SalaryCertificate) return StatusCode(403, new { message = MemberReportService.NoSalaryCertificateAccess });
        var (doc, message) = await _reports.SalaryCertificateAsync(who.Domain, who.CompanyCode, who.EmployeeCode, incomeYear, ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same certificate as a tagged PDF in the legacy look. "Not available" answers 409 <c>{message}</c>.</summary>
    [HttpGet("salary-certificate.pdf")]
    public async Task<IActionResult> SalaryCertificateFile([FromQuery] string incomeYear, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.SalaryCertificate, ct)) return StatusCode(403, new { message = MemberReportService.NoSalaryCertificatePermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).SalaryCertificate) return StatusCode(403, new { message = MemberReportService.NoSalaryCertificateAccess });
        var (doc, message) = await _reports.SalaryCertificateAsync(who.Domain, who.CompanyCode, who.EmployeeCode, incomeYear, ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"salary-certificate-{incomeYear}.pdf");
    }

    // ---- 7.7 PF certificate ---------------------------------------------------------------------------------------------------------------------------------
    private static readonly Regex PfYearPattern = new(@"^\d{4}(-\d{4})?$", RegexOptions.Compiled);

    /// <summary>
    /// EmployeePFCertificate2: the PF statement of the signed-in member up to a month of a PF year (HTML). <c>pfYear</c> as the Home list has it ("2012-2013" or "2015"), <c>month</c> 1 - 12. Report event PfCertificate
    /// (7) of the role "member": 403 <c>{message}</c> without CanRead; then the company switch CanSeePFCertificate: 403 with the "You don't have access ..." text. "Not yet processed" and "No data found for this
    /// period." are short paragraphs.
    /// </summary>
    [HttpGet("pf-certificate")]
    public async Task<IActionResult> PfCertificate([FromQuery] string pfYear, [FromQuery] int month, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (string.IsNullOrEmpty(pfYear) || !PfYearPattern.IsMatch(pfYear)) return Bad("PF year must look like 2012-2013 or 2015.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.PfCertificate, ct)) return StatusCode(403, new { message = MemberReportService.NoPfPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).PfCertificate) return StatusCode(403, new { message = MemberReportService.NoPfAccess });
        var (doc, message) = await _reports.PfCertificateAsync(who.Domain, who.CompanyCode, company.CompanyName, who.EmployeeCode, pfYear, month, LogoUrl(company), LogoBytes(company), ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same statement as a tagged PDF in the legacy look. The legacy messages answer 409 <c>{message}</c>.</summary>
    [HttpGet("pf-certificate.pdf")]
    public async Task<IActionResult> PfCertificateFile([FromQuery] string pfYear, [FromQuery] int month, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (string.IsNullOrEmpty(pfYear) || !PfYearPattern.IsMatch(pfYear)) return Bad("PF year must look like 2012-2013 or 2015.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.PfCertificate, ct)) return StatusCode(403, new { message = MemberReportService.NoPfPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).PfCertificate) return StatusCode(403, new { message = MemberReportService.NoPfAccess });
        var (doc, message) = await _reports.PfCertificateAsync(who.Domain, who.CompanyCode, company.CompanyName, who.EmployeeCode, pfYear, month, LogoUrl(company), LogoBytes(company), ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"pf-certificate-{pfYear}-{month:00}.pdf");
    }

    // ---- 7.8 cost to the company (reimbursement of expense claims) -------------------------------------------------------------------------------------------
    /// <summary>
    /// CosttotheCompany2: the reimbursement of expense claims of the signed-in member for a month (HTML; "Cost to the Company"). Report event CosttotheCompany of the role "member" — the legacy constant is 3, the SAME
    /// number as the monthly tax computation, so that flag decides: 403 <c>{message}</c> without CanRead; then the company switch CanSeeCostToTheCompanyReport: 403 with the "You don't have access ..." text. No month
    /// gate (the legacy had none). A month without data answers the legacy word "sorry" as a short paragraph.
    /// </summary>
    [HttpGet("cost-to-the-company")]
    public async Task<IActionResult> CostToTheCompany([FromQuery] string incomeYear, [FromQuery] int month, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.CosttotheCompany, ct)) return StatusCode(403, new { message = MemberReportService.NoCostPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).CostToTheCompany) return StatusCode(403, new { message = MemberReportService.NoCostAccess });
        var (doc, message) = await _reports.CostToTheCompanyAsync(who.Domain, who.CompanyCode, who.EmployeeCode, incomeYear, month, LogoUrl(company), LogoBytes(company), ct);
        return Html(doc is null ? new MemberReportResult(System.Net.WebUtility.HtmlEncode(message ?? ""), true) : new MemberReportResult(ReportDocumentHtml.Render(doc)));
    }

    /// <summary>The same report as a tagged PDF in the legacy look. "sorry" answers 409 <c>{message}</c>.</summary>
    [HttpGet("cost-to-the-company.pdf")]
    public async Task<IActionResult> CostToTheCompanyFile([FromQuery] string incomeYear, [FromQuery] int month, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.CosttotheCompany, ct)) return StatusCode(403, new { message = MemberReportService.NoCostPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).CostToTheCompany) return StatusCode(403, new { message = MemberReportService.NoCostAccess });
        var (doc, message) = await _reports.CostToTheCompanyAsync(who.Domain, who.CompanyCode, who.EmployeeCode, incomeYear, month, LogoUrl(company), LogoBytes(company), ct);
        if (doc is null) return Conflict(new { message });
        return File(ReportDocumentPdf.Create(doc), "application/pdf", $"cost-to-the-company-{incomeYear}-{month:00}.pdf");
    }

    // ---- 7.9 other reports (the PDF files HR published) --------------------------------------------------------------------------------------------------------
    /// <summary>
    /// PDFReport2 / GetPdfList(): the PDF files published for the signed-in member (the "Others  Reports" window: SL, Description, Created Date, File Link). Report event Pdf (9) of the role "member": 403 <c>{message}</c>
    /// without CanRead (the legacy answered null = nothing); then the company switch CanSeePDFReport (the legacy only hid the button; the API checks it now): 403. No file = 404 "Data not available.".
    /// The answer is a list of <c>{ id, description, createdDate, fileName }</c>; the file itself is <c>pdfs/{id}/file</c>.
    /// </summary>
    [HttpGet("pdfs"), NoActivityLog]
    public async Task<IActionResult> Pdfs(CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.Pdf, ct)) return StatusCode(403, new { message = MemberReportService.NoPdfPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).OtherReports) return StatusCode(403, new { message = MemberReportService.NoPdfAccess });
        var list = await _reports.PdfListAsync(who.Domain, who.CompanyCode, who.EmployeeCode, ct);
        return list is null ? NotFound(new { message = MemberReportService.PdfNotAvailable })
            : Ok(list.Select(p => new { id = p.Id, description = p.Description, createdDate = MemberReportService.PdfDate(p.EditedDate), fileName = MemberReportService.PdfLinkText(p.PdfUrl) }));
    }

    /// <summary>
    /// The file of one of the member's own published PDFs (the legacy link opened a public URL; now the caller is checked: the file must belong to the signed-in member and be published). 404 <c>{message}</c> otherwise
    /// or when the file is not in the PDF folder.
    /// </summary>
    [HttpGet("pdfs/{id:int}/file")]
    public async Task<IActionResult> PdfFile(int id, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.Pdf, ct)) return StatusCode(403, new { message = MemberReportService.NoPdfPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberAccess(company, who).OtherReports) return StatusCode(403, new { message = MemberReportService.NoPdfAccess });
        var row = await _reports.PdfRowAsync(who.Domain, who.CompanyCode, id, who.EmployeeCode, ct);
        var file = row is null ? null : MemberReportService.ResolvePdfFile(_reports.PdfFolder(_env.ContentRootPath), row.PdfUrl);
        if (file is null) return NotFound(new { message = MemberReportService.PdfFileMissing });
        return PhysicalFile(file, "application/pdf", Path.GetFileName(file));
    }

    // ---- 7.2 employee details -----------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// EmployeeDetail2: the personal details of the signed-in member (HTML). Report event: EmployeeDetails (2) of the role "member"; 403 <c>{message}</c> without CanRead. "No data found." when the employee row
    /// is missing. (The legacy crashed with a NullReference when the member role had no row for the event; here that is the same 403.)
    /// </summary>
    [HttpGet("employee-details")]
    public async Task<IActionResult> EmployeeDetails(CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.EmployeeDetails, ct)) return StatusCode(403, new { message = NoDetailsPermission });
        return Html(await _reports.MemberEmployeeDetailsAsync(who, ct));
    }

    /// <summary>The same details as a tagged PDF. "No data found." answers 409 <c>{message}</c>.</summary>
    [HttpGet("employee-details.pdf")]
    public async Task<IActionResult> EmployeeDetailsFile(CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.EmployeeDetails, ct)) return StatusCode(403, new { message = NoDetailsPermission });
        var d = await _reports.EmployeeDetailsAsync(who.Domain, who.CompanyCode, who.EmployeeCode, ct);
        if (d is null) return Conflict(new { message = MemberReportService.NoDetailsFound });
        return File(MemberReportService.EmployeeDetailsPdf(d, giz: false), "application/pdf", $"employee-details-{who.EmployeeCode}.pdf");
    }

    // ---- 7.3 investment letter ----------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// InvestmentLetter2: the investment notification letter of the signed-in member for an income year (HTML). Report event Investment (6) of the role "member": 403 <c>{message}</c> without CanRead; then the
    /// company switch CanSeeInvestmentLetter (forced off for two GIZ employees, as the member dashboard did): 403 with the "You don't have access ..." text. The messages "not available in the system" /
    /// "not applicable for you" are shown as a short paragraph.
    /// </summary>
    [HttpGet("investment-letter")]
    public async Task<IActionResult> InvestmentLetter([FromQuery] string incomeYear, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.Investment, ct)) return StatusCode(403, new { message = MemberReportService.NoInvestmentPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberMaySeeInvestmentLetter(company, who)) return StatusCode(403, new { message = MemberReportService.NoInvestmentAccess });
        return Html(await _reports.MemberInvestmentLetterAsync(who, company, incomeYear, ct));
    }

    /// <summary>The same letter as a tagged PDF in the legacy layout. The "not available" / "not applicable" messages answer 409 <c>{message}</c>.</summary>
    [HttpGet("investment-letter.pdf")]
    public async Task<IActionResult> InvestmentLetterFile([FromQuery] string incomeYear, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.Investment, ct)) return StatusCode(403, new { message = MemberReportService.NoInvestmentPermission });
        var company = await CompanyAsync(who, ct);
        if (!MemberReportService.MemberMaySeeInvestmentLetter(company, who)) return StatusCode(403, new { message = MemberReportService.NoInvestmentAccess });
        var (data, message) = await _reports.InvestmentLetterAsync(who.Domain, who.CompanyCode, who.EmployeeCode, incomeYear, company.CanExcludingPF, ct);
        if (data is null) return Conflict(new { message });
        return File(InvestmentLetterPdf.Create(data), "application/pdf", $"investment-letter-{incomeYear}.pdf");
    }

    /// <summary>The company logo file for the PDF (null when missing). The path comes from the database; it must stay inside the web root.</summary>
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

    /// <summary>
    /// The same payslip as a tagged PDF (PDF/UA, QuestPDF) — web and app show / download this one file. The three legacy messages (awaiting final approval, too many months back, no salary data) are
    /// answered as 409 with <c>{ "message": "..." }</c> instead of a file.
    /// </summary>
    [HttpGet("payslip.pdf")]
    public async Task<IActionResult> PayslipFile([FromQuery] string incomeYear, [FromQuery] int month, CancellationToken ct)
    {
        if (Who() is not { } who) return Bad("Your account has no company or employee code.");
        if (!ValidIncomeYear(incomeYear)) return Bad("Income year must look like 2015-2016.");
        if (month is < 1 or > 12) return Bad("Month must be a number from 1 to 12.");
        if (!await _reports.MemberRoleCanReadAsync(WebEventValue.Payslip, ct)) return StatusCode(403, new { message = NoPermission });
        var company = await CompanyAsync(who, ct);
        var (data, message) = await _reports.PayslipDataAsync(who, company, incomeYear, month, ct);
        if (data is null) return Conflict(new { message });
        var bytes = PayslipPdf.Create(data, LogoBytes(company));
        return File(bytes, "application/pdf", $"payslip-{data.Year}-{month:00}.pdf");
    }
}
