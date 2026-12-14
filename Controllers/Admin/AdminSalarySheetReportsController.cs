using System.Security.Claims;
using BCSHRS.Controllers.AdminPages;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Controllers.Admin;

public class RoleEventRow
{
    public int RoleWebEventId { get; set; }
    public Guid RoleId { get; set; }
    public int WebEventId { get; set; }
    public string? Module { get; set; }
    public bool CanCreate { get; set; }
    public bool CanRead { get; set; }
    public bool CanUpdate { get; set; }
    public bool CanDelete { get; set; }
}

/// <summary>
/// Step 5.0, the base of all reports: the report selection page Member/SalarySheetReport.aspx (menu SalarySheet) — its drop-down loaders, the per-role report access
/// (GetReportAccess) and the company information every report needs (Session["UserCompanyInfo"]). The report parameters that the legacy passed from this page to the
/// viewers in Session (startPeriod, endPeriod, reportId, sortOrder, groupItem, emp_cat, empCode, costcenter, location, division, currency, incomeYear) are request
/// parameters of each report endpoint in the next steps.
/// </summary>
[ApiController]
[Route("api/admin/reports")]
[LogDataAccess]      // L7: the salary sheet reports are logged; company, filters, access and limit are [NoActivityLog]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminSalarySheetReportsController : ControllerBase, IActionFilter
{
    private readonly ReportFoundationService _foundation;
    private readonly EmployeeBasicInfoService _lists;
    private readonly PermissionService _permissions;
    private readonly IdpDbContext _db;
    private readonly VerticalReportService _vertical;
    private readonly SalarySheetService _sheet;
    private readonly CostAnalysisService _analysis;
    private readonly Section50Service _section50;
    public AdminSalarySheetReportsController(ReportFoundationService foundation, EmployeeBasicInfoService lists, PermissionService permissions, IdpDbContext db, VerticalReportService vertical, SalarySheetService sheet, CostAnalysisService analysis, Section50Service section50)
    { _foundation = foundation; _lists = lists; _permissions = permissions; _db = db; _vertical = vertical; _sheet = sheet; _analysis = analysis; _section50 = section50; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private int ProfileId => int.TryParse(User.FindFirstValue("companyProfileId"), out var id) ? id : 0;

    /// <summary>Session["UserCompanyInfo"]: the company of the login with its stored code. Read on every call (the legacy kept the copy taken at login).</summary>
    private async Task<CompanyInformationModel> CompanyAsync(CancellationToken ct) =>
        await _foundation.GetCompanyAsync(Domain, User.FindFirstValue("companyCode") ?? "", ProfileId, ct) ?? throw new InvalidOperationException("Company not found.");

    /// <summary>The company information object (income year, report switches, deduction captions, number of months ...).</summary>
    [HttpGet("company"), NoActivityLog]
    public async Task<IActionResult> Company(CancellationToken ct) => Ok(await CompanyAsync(ct));

    // ---- the loaders of the selection page (page flag: SalarySheet, Read) ------------------------------------------------------------------------------
    [HttpGet("filters/income-years"), HasPermission(WebEventValue.SalarySheet, Operation.Read), NoActivityLog]
    public async Task<IActionResult> IncomeYears(CancellationToken ct) => Ok(await _foundation.IncomeYearsAsync(Domain, (await CompanyAsync(ct)).CompanyCode, ct) ?? []);

    [HttpGet("filters/divisions"), HasPermission(WebEventValue.SalarySheet, Operation.Read), NoActivityLog]
    public async Task<IActionResult> Divisions(CancellationToken ct) => Ok((await _foundation.DivisionsAsync(Domain, (await CompanyAsync(ct)).CompanyCode, ct)).Select(x => new { divisionName = x.Name, divisionCode = x.Code }));

    [HttpGet("filters/locations"), HasPermission(WebEventValue.SalarySheet, Operation.Read), NoActivityLog]
    public async Task<IActionResult> Locations(CancellationToken ct) => Ok((await _foundation.LocationsAsync(Domain, (await CompanyAsync(ct)).CompanyCode, ct)).Select(x => new { branchName = x.Name, branchCode = x.Code }));

    [HttpGet("filters/cost-centers"), HasPermission(WebEventValue.SalarySheet, Operation.Read), NoActivityLog]
    public async Task<IActionResult> CostCenters(CancellationToken ct) => Ok((await _foundation.CostCentersAsync(Domain, (await CompanyAsync(ct)).CompanyCode, ct)).Select(x => new { costcenterName = x.Name, costcenterCode = x.Code }));

    [HttpGet("filters/emp-categories"), HasPermission(WebEventValue.SalarySheet, Operation.Read), NoActivityLog]
    public async Task<IActionResult> EmpCategories(CancellationToken ct) => Ok(await _lists.EmpCategoriesAsync(Domain, ct) ?? []);

    /// <summary>
    /// LoadCurrentDate + the hidden CurrentMonth value: the latest month of the salary log. 200 { absoluteMonth, monthRemaining, currentDate, label, noOfMonth };
    /// 404 when the company has no salary log yet (the legacy left the date boxes empty). <c>noOfMonth</c> is the company's number of months (CalculateLimit).
    /// </summary>
    [HttpGet("filters/current-month"), HasPermission(WebEventValue.SalarySheet, Operation.Read), NoActivityLog]
    public async Task<IActionResult> CurrentMonth(CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var m = await _foundation.CurrentMonthAsync(Domain, company.CompanyCode, ct);
        if (m is null) return NotFound(new { message = "No salary has been processed yet." });
        var (date, label) = ReportPeriod.Current(m.AbsoluteMonth);
        return Ok(new { m.AbsoluteMonth, m.MonthRemaining, currentDate = date, label, noOfMonth = company.NoofMonth });
    }

    /// <summary>LoadCurrencyDropDownList: the currencies of the current month's salary log (the legacy failed with a NullReference when there is none).</summary>
    [HttpGet("filters/currencies"), HasPermission(WebEventValue.SalarySheet, Operation.Read), NoActivityLog]
    public async Task<IActionResult> Currencies(CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var m = await _foundation.CurrentMonthAsync(Domain, company.CompanyCode, ct) ?? throw new NullReferenceException("Object reference not set to an instance of an object.");
        return Ok(await _foundation.CurrenciesAsync(Domain, company.CompanyCode, m.AbsoluteMonth, m.AbsoluteMonth, ct));
    }

    /// <summary>
    /// The selection page's WebMethod GetReportAccess = WebMenuManager.GetRoleWebReports(roleId): every web event of the module (the report buttons) with the flags of the
    /// admin's role (a button without a role row is not selectable). The legacy WebMethod had no menu check, only the session.
    /// </summary>
    [HttpGet("access"), NoActivityLog]
    public async Task<IActionResult> Access(CancellationToken ct)
    {
        var name = User.FindFirstValue("name");
        if (name is null) return Unauthorized();
        var roleId = await _permissions.GetRoleIdAsync(name, ProfileId, ct);
        if (roleId is null) return Ok(Array.Empty<RoleReportAccess>());

        var roleRows = await _db.Database.SqlQueryRaw<RoleEventRow>("EXEC dbo.SelectRoleWiseWebEvents @roleId = {0}", roleId.Value.ToString()).ToListAsync(ct);
        var events = await _db.Database.SqlQueryRaw<WebEventRowDto>("SELECT WebEventId, FormName, ActionName, Description FROM dbo.WebEvents WHERE Module = 'BCSHRS' ORDER BY WebEventId").ToListAsync(ct);

        return Ok(events.Select(e =>
        {
            var row = roleRows.FirstOrDefault(r => r.WebEventId == e.WebEventId);
            return row is null
                ? new RoleReportAccess(0, Guid.Empty, e.WebEventId, null, false, false, false, false, e.Description, e.ActionName)
                : new RoleReportAccess(row.RoleWebEventId, row.RoleId, e.WebEventId, row.Module, row.CanCreate, row.CanRead, row.CanUpdate, row.CanDelete, e.Description, e.ActionName);
        }));
    }

    /// <summary>
    /// CalculateLimit of the selection page for a typed period (dates as typed, "MMM-yyyy" or any date): the start / end the viewers receive. The vertical reports and
    /// Section 50 skip this rule in the legacy; the report endpoints decide per report.
    /// </summary>
    [HttpGet("limit"), HasPermission(WebEventValue.SalarySheet, Operation.Read), NoActivityLog]
    public async Task<IActionResult> Limit([FromQuery] string from, [FromQuery] string to, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var m = await _foundation.CurrentMonthAsync(Domain, company.CompanyCode, ct);
        if (m is null) return NotFound(new { message = "No salary has been processed yet." });
        var (start, end) = ReportPeriod.CalculateLimit(ReportPeriod.Parse(from), ReportPeriod.Parse(to), ReportPeriod.Current(m.AbsoluteMonth).CurrentDate, company.NoofMonth);
        return Ok(new { startPeriod = start, endPeriod = end });
    }
    // ---- step 5.1: the vertical reports ------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The report buttons of the selection page were shown by the role's report event (RoleWebEvents.CanRead, see GET access); the viewer pages themselves checked only the
    /// session. The API checks the event itself.
    /// </summary>
    private async Task<bool> CanReadReportAsync(int webEventId, CancellationToken ct)
    {
        var name = User.FindFirstValue("name");
        var roleId = name is null ? null : await _permissions.GetRoleIdAsync(name, ProfileId, ct);
        if (roleId is null) return false;
        return await _db.Database.SqlQueryRaw<bool>(
            "SELECT CAST(ISNULL(MAX(CAST(CanRead AS int)), 0) AS bit) AS Value FROM dbo.RoleWebEvents WHERE RoleId = {0} AND WebEventId = {1} AND Module = 'BCSHRS'",
            roleId.Value, webEventId).SingleAsync(ct);
    }

    /// <summary>
    /// VerticalCostCenterSummary.aspx: the cost-centre summary of a period as rows (cost centre, item, account text, amount, type E / D). from / to = the two date boxes
    /// ("Jun-2016" or "2016-06"); CalculateLimit is NOT applied (as the legacy button). Report event: VerticalCostcenterSummary. 404 when the period has no data
    /// (the legacy redirected back to the selection page).
    /// </summary>
    [HttpGet("vertical-cost-center-summary")]
    public async Task<IActionResult> VerticalCostCenterSummary([FromQuery] string from, [FromQuery] string to, CancellationToken ct)
    {
        if (!await CanReadReportAsync(WebEventValue.VerticalCostcenterSummary, ct)) return Forbid();
        var (abs1, abs2, monthOrPeriod, period) = VerticalReportService.Header(ReportPeriod.Parse(from), ReportPeriod.Parse(to));
        var company = await CompanyAsync(ct);
        var rows = await _vertical.CostCenterSummaryAsync(Domain, company.CompanyCode, abs1, abs2, ct);
        return rows is null ? NotFound(new { message = "No data for the selected period." }) : Ok(new VerticalReport(company.CompanyName, monthOrPeriod, period, rows));
    }

    /// <summary>
    /// VerticalEmployeeSalarySheet.aspx: every employee's salary items and deductions of a period (one row per item). The legacy page received a cost centre too but did not
    /// use it (a chosen cost centre sent the user to SalarySheetViewer instead). Report event: VerticalEmployeeDetails. 404 when the period has no data.
    /// </summary>
    [HttpGet("vertical-employee")]
    public async Task<IActionResult> VerticalEmployee([FromQuery] string from, [FromQuery] string to, CancellationToken ct)
    {
        if (!await CanReadReportAsync(WebEventValue.VerticalEmployeeDetails, ct)) return Forbid();
        var (abs1, abs2, monthOrPeriod, period) = VerticalReportService.Header(ReportPeriod.Parse(from), ReportPeriod.Parse(to));
        var company = await CompanyAsync(ct);
        var rows = await _vertical.EmployeeSheetAsync(Domain, company.CompanyCode, abs1, abs2, ct);
        return rows is null ? NotFound(new { message = "No data for the selected period." }) : Ok(new VerticalReport(company.CompanyName, monthOrPeriod, period, rows));
    }

    // ---- step 5.2: the salary sheet viewer ----------------------------------------------------------------------------------------------------------------

    /// <summary>The report event (RoleWebEvents) behind each button of the selection page: 1 SingleEmployeeDetailed (10), 2 AllEmployeeDetailed (11), 3 CostCenterDetailed (12), 4 CostCenterSummary (13), 5 LocationWiseDetailed (14), 6 LocationWiseSummary (15), 7 DivisionWiseDetailed (16), 8 LocalStaffDetailed (17), 9 ExpatriateStaffDetailed (18), 11 AllEmployeeDetailedSegregatedTax (23).</summary>
    private static readonly Dictionary<int, int> SheetEvents = new() { [1] = 10, [2] = 11, [3] = 12, [4] = 13, [5] = 14, [6] = 15, [7] = 16, [8] = 17, [9] = 18, [11] = 23 };

    /// <summary>
    /// SalarySheetViewer.aspx (reportId 1, 2, 3 with a cost centre, 4, 5, 6, 7, 8, 9, 11). The selection page's CalculateLimit is applied first (all these buttons did).
    /// reportId: 1 one employee (needs empCode) · 2 all employees (currency) · 3 cost centre (costCenterCode, costCenterName, currency) · 4 cost-centre summary (currency) ·
    /// 5 location (locationCode, locationName) · 6 location summary · 7 division (divisionCode, divisionName) · 8 local · 9 expatriate · 11 segregated tax.
    /// empCat filters 5-9 and 11 only (the legacy SPs of 2, 3, 4 take no category). sortOrder = sort the columns by the component number; groupItem = use the component groups
    /// (switches sortOrder off). 3 without a cost centre and 10 are other viewers (step 5.3): 400.
    /// </summary>
    [HttpGet("salary-sheet")]
    public async Task<IActionResult> SalarySheet([FromQuery] SalarySheetQuery q, CancellationToken ct)
    {
        if (!SalarySheetService.IsSupported(q.ReportId) || (q.ReportId == 3 && string.IsNullOrEmpty(q.CostCenterCode)))
            return BadRequest(new { message = "This report is not part of the salary sheet viewer." });
        if (!await CanReadReportAsync(SheetEvents[q.ReportId], ct)) return Forbid();

        var company = await CompanyAsync(ct);
        var current = await _foundation.CurrentMonthAsync(Domain, company.CompanyCode, ct);
        if (current is null) return NotFound(new { message = "No salary has been processed yet." });
        var (start, end) = ReportPeriod.CalculateLimit(ReportPeriod.Parse(q.From), ReportPeriod.Parse(q.To), ReportPeriod.Current(current.AbsoluteMonth).CurrentDate, company.NoofMonth);

        var p = new SalarySheetParameters
        {
            ReportId = q.ReportId, AbsStart = start.Year * 100 + start.Month, AbsEnd = end.Year * 100 + end.Month, EmpCode = q.EmpCode, EmpCat = q.EmpCat,
            CostCenterCode = q.CostCenterCode, CostCenterName = q.CostCenterName, LocationCode = q.LocationCode, LocationName = q.LocationName,
            DivisionCode = q.DivisionCode, DivisionName = q.DivisionName, Currency = q.Currency, SortOrder = q.SortOrder, GroupItem = q.GroupItem,
        };
        try { return Ok(await _sheet.BuildAsync(Domain, company, p, (start, end), ct)); }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
    }

    // ---- step 5.3: the two nested viewers ---------------------------------------------------------------------------------------------------------------

    /// <summary>The selection page's CalculateLimit for a typed period (both viewers' buttons applied it); null when the company has no salary log (the legacy failed).</summary>
    private async Task<(CompanyInformationModel Company, DateTime Start, DateTime End)?> LimitedPeriodAsync(string from, string to, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var current = await _foundation.CurrentMonthAsync(Domain, company.CompanyCode, ct);
        if (current is null) return null;
        var (start, end) = ReportPeriod.CalculateLimit(ReportPeriod.Parse(from), ReportPeriod.Parse(to), ReportPeriod.Current(current.AbsoluteMonth).CurrentDate, company.NoofMonth);
        return (company, start, end);
    }

    /// <summary>
    /// CostcenterReportViewer.aspx (reportId 3 without a cost centre): every cost centre of the period, each with its employees. currency = the page's currency list.
    /// Report event CostCenterDetailed (12). The columns are always ordered by name; every amount is made positive before it is added up (so deductions are positive); net payable = salary minus deductions;
    /// — all as the legacy page.
    /// </summary>
    [HttpGet("cost-center-detailed")]
    public async Task<IActionResult> CostCenterDetailed([FromQuery] string from, [FromQuery] string to, [FromQuery] string? currency, [FromQuery] bool sortOrder, [FromQuery] bool groupItem, CancellationToken ct)
    {
        if (!await CanReadReportAsync(12, ct)) return Forbid();
        var period = await LimitedPeriodAsync(from, to, ct);
        if (period is null) return NotFound(new { message = "No salary has been processed yet." });
        var (company, start, end) = period.Value;
        return Ok(await _sheet.BuildCostCenterAllAsync(Domain, company, start.Year * 100 + start.Month, end.Year * 100 + end.Month, currency, sortOrder, groupItem, (start, end), ct));
    }

    /// <summary>
    /// LoactionCostcenterSummaryViewer.aspx (reportId 10): every location with its cost centres. empCat filters the SP. Report event LocationCostcenterSummary (22). Same
    /// arithmetic as the cost-centre viewer.
    /// </summary>
    [HttpGet("location-costcenter-summary")]
    public async Task<IActionResult> LocationCostCenterSummary([FromQuery] string from, [FromQuery] string to, [FromQuery] string? empCat, [FromQuery] bool sortOrder, [FromQuery] bool groupItem, CancellationToken ct)
    {
        if (!await CanReadReportAsync(22, ct)) return Forbid();
        var period = await LimitedPeriodAsync(from, to, ct);
        if (period is null) return NotFound(new { message = "No salary has been processed yet." });
        var (company, start, end) = period.Value;
        return Ok(await _sheet.BuildLocationCostCenterAsync(Domain, company, start.Year * 100 + start.Month, end.Year * 100 + end.Month, empCat, sortOrder, groupItem, (start, end), ct));
    }

    // ---- step 5.4: cost analysis (variance report) --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// CostAnalysisReport.aspx LoadCurrentDate: the default boxes — the month BEFORE the current salary month and the current salary month ("MMM-yyyy"). 404 without a salary log.
    /// Page menu: CostAnalysisReport (34) Read.
    /// </summary>
    [HttpGet("cost-analysis/defaults"), HasPermission(WebEventValue.CostAnalysisReport, Operation.Read), NoActivityLog]
    public async Task<IActionResult> CostAnalysisDefaults(CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        var m = await _foundation.CurrentMonthAsync(Domain, company.CompanyCode, ct);
        if (m is null) return NotFound(new { message = "No salary has been processed yet." });
        var (date, label) = ReportPeriod.Current(m.AbsoluteMonth);
        return Ok(new { from = date.AddMonths(-1).ToString("MMM-yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US")), to = label, currentDate = date });
    }

    /// <summary>
    /// CostAnalysisReportViewer.aspx (button "Variance Report", reportId 1): per employee and component, the amount of the "to" month minus the amount of the "from" month
    /// (two single-month calls of proc_sal_sheet_CC_all); deductions are made positive; net = salary difference minus deduction difference. The page's CalculateLimit is
    /// commented out in the legacy: NOT applied. The legacy button had no report event, only the page menu CostAnalysisReport (34).
    /// </summary>
    [HttpGet("cost-analysis"), HasPermission(WebEventValue.CostAnalysisReport, Operation.Read)]
    public async Task<IActionResult> CostAnalysis([FromQuery] string from, [FromQuery] string to, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        return Ok(await _analysis.BuildAsync(Domain, company, ReportPeriod.Parse(from), ReportPeriod.Parse(to), ct));
    }

    // ---- step 5.5: Section 50 ----------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The "Section 50" button of the selection page → NewSection150Mapping.aspx: the 23-column Section 50 table for the START month of the period (the page prints
    /// "For the month of: {start month}", but the salary rows and challans cover the whole from-to period). incomeYear = the income-year list value (it selects the previous
    /// income of the tax-deduction column). The button did NOT apply CalculateLimit. Report event Section50Report (19), checked by the API (the legacy only hid the button).
    /// </summary>
    [HttpGet("section-50")]
    public async Task<IActionResult> Section50([FromQuery] string from, [FromQuery] string to, [FromQuery] string? incomeYear, CancellationToken ct)
    {
        if (!await CanReadReportAsync(WebEventValue.Section50Report, ct)) return Forbid();
        var company = await CompanyAsync(ct);
        return Ok(await _section50.BuildAsync(Domain, company, ReportPeriod.Parse(from), ReportPeriod.Parse(to), incomeYear, ct));
    }
}

public class SalarySheetQuery
{
    public int ReportId { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string? EmpCode { get; set; }
    public string? EmpCat { get; set; }
    public string? CostCenterCode { get; set; }
    public string? CostCenterName { get; set; }
    public string? LocationCode { get; set; }
    public string? LocationName { get; set; }
    public string? DivisionCode { get; set; }
    public string? DivisionName { get; set; }
    public string? Currency { get; set; }
    public bool SortOrder { get; set; }
    public bool GroupItem { get; set; }
}
