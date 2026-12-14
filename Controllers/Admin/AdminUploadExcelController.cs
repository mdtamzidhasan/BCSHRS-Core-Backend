using System.Security.Claims;
using BCSHRS.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Admin;

/// <summary>
/// Step 6.4: Member/UploadExcelFIle.aspx and the legacy UploadExcelController (menu Upload Excel, 31). The legacy page and its Web API checked only the session; here Read of the menu is needed to
/// upload, read and list, and Create or Update to save. The workbook and the rows that were read stay on the server (the legacy kept them in Session), per admin, 30 minutes after the last use.
/// </summary>
[ApiController]
[Route("api/admin/upload-excel")]
[Authorize(Policy = BCSHRS.Data.AuthServiceExtensions.DesktopAdminPolicy)]
public class AdminUploadExcelController : ControllerBase, IActionFilter
{
    private readonly UploadExcelService _upload;
    private readonly UploadStore _store;
    private readonly ReportFoundationService _foundation;
    public AdminUploadExcelController(UploadExcelService upload, UploadStore store, ReportFoundationService foundation) { _upload = upload; _store = store; _foundation = foundation; }

    [NonAction]                           // not an action: without it the routing sees an action with no HTTP verb and a browser preflight (OPTIONS) is ambiguous
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Desktop) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    private string Domain => User.FindFirstValue("domain") ?? "";
    private int ProfileId => int.TryParse(User.FindFirstValue("companyProfileId"), out var id) ? id : 0;
    private string UserName => User.FindFirstValue("name") ?? "";
    private string Owner => UserName + "|" + (User.FindFirstValue("companyCode") ?? "") + "|" + ProfileId;

    private async Task<CompanyInformationModel> CompanyAsync(CancellationToken ct) =>
        await _foundation.GetCompanyAsync(Domain, User.FindFirstValue("companyCode") ?? "", ProfileId, ct) ?? throw new InvalidOperationException("Company not found.");

    private IActionResult Refused(UploadExcelException ex) => BadRequest(new { message = ex.Message });

    // ---- the drop-down lists of the page ---------------------------------------------------------------------------------------------------------

    /// <summary>The "Information Type" drop-down.</summary>
    [HttpGet("info-types"), HasPermission(WebEventValue.UploadExcel, Operation.Read)]
    public IActionResult InfoTypes() => Ok(UploadExcelService.InfoTypes);

    /// <summary>
    /// The "Database Field Name" drop-down of an information type: Basic Information = every property of the employee (GetBasicInfoList), Earnings = the company's salary components (GetEarningList),
    /// Deduction = the captions (GetDeductionList), Effective Date = Retro, OT. New Employee has none.
    /// </summary>
    [HttpGet("fields"), HasPermission(WebEventValue.UploadExcel, Operation.Read)]
    public async Task<IActionResult> Fields([FromQuery] string infoType, CancellationToken ct)
    {
        var company = await CompanyAsync(ct);
        return infoType switch
        {
            "Basic Information" => Ok(UploadExcelService.BasicFields.Select(f => f.Name)),
            "Earnings" => Ok((await _upload.SalaryComponentsAsync(Domain, company, ct)).Select(c => c.Name)),
            "Deduction" => Ok(UploadExcelService.DeductionList(company)),
            "Effective Date" => Ok(new[] { "Retro", "OT" }),
            "New Employee" => Ok(Array.Empty<string>()),
            _ => BadRequest(new { message = "Unknown information type." }),
        };
    }

    /// <summary>GetIncomeYearList (the Effective Date type): the income years of the company.</summary>
    [HttpGet("income-years"), HasPermission(WebEventValue.UploadExcel, Operation.Read)]
    public async Task<IActionResult> IncomeYears(CancellationToken ct) => Ok(await _foundation.IncomeYearsAsync(Domain, (await CompanyAsync(ct)).CompanyCode, ct) ?? []);

    // ---- upload and read -------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// UploadFile: the Excel workbook (.xls / .xlsx, 5 MB at most) as multipart form data, field "file". 200 { uploadId, sheets } — the worksheet names; 400 { message } when the file cannot be read.
    /// </summary>
    [HttpPost("upload"), HasPermission(WebEventValue.UploadExcel, Operation.Read)]
    [RequestSizeLimit(UploadExcelService.MaxFileBytes + 1024 * 1024)]
    public IActionResult Upload(IFormFile? file)
    {
        if (file is null || file.Length == 0) return BadRequest(new { message = "Error: No file found" });
        if (file.Length > UploadExcelService.MaxFileBytes) return BadRequest(new { message = "The file is larger than 5 MB." });
        try
        {
            using var stream = new MemoryStream();
            file.CopyTo(stream);
            stream.Position = 0;
            var book = UploadExcelService.Parse(Owner, stream);
            return Ok(new { uploadId = _store.Add(book), fileName = Path.GetFileName(file.FileName), sheets = book.Sheets.Select(s => s.Name) });
        }
        catch (UploadExcelException ex) { return Refused(ex); }
    }

    public record ReadRequest(string UploadId, string WorkSheetName, string InfoType, string? FieldName, int EmployeeCodeCol, int ValueCol, string? IncomeYear, string? ProcessedMonth);

    /// <summary>
    /// ReadData (Basic Information, Earnings, Deduction, Effective Date): the lines of the worksheet — { id, employeeCode, employeeName, employeeDesignation, fieldValue, status … } — status false = the
    /// code is not an employee of the company (the page showed such a line in red). The columns are counted from 1.
    /// </summary>
    [HttpPost("read"), HasPermission(WebEventValue.UploadExcel, Operation.Read), NoActivityLog]   // preview only, nothing is saved
    public async Task<IActionResult> Read([FromBody] ReadRequest request, CancellationToken ct)
    {
        try
        {
            var book = _store.Get(request.UploadId, Owner);
            if (request.InfoType == "New Employee" || !UploadExcelService.InfoTypes.Contains(request.InfoType)) return BadRequest(new { message = "Choose an information type with one value per employee." });
            var rows = await _upload.ReadAsync(book, new UploadReadRequest(request.UploadId, request.WorkSheetName, request.InfoType, request.FieldName, request.EmployeeCodeCol, request.ValueCol, request.IncomeYear, request.ProcessedMonth), Domain, await CompanyAsync(ct), ct);
            return Ok(rows);
        }
        catch (UploadExcelException ex) { return Refused(ex); }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException) { return BadRequest(new { message = ex.Message }); }
    }

    public record ReadNewEmployeeRequest(string UploadId, string WorkSheetName);

    /// <summary>
    /// ReadDataNewEmployee: the employees of the fixed template as the four tables of the page (Fundaments, JOB SPECIFICATION, Bank Advice, miscellaneous). A row that cannot be converted is left out.
    /// 200 { count, tabs }.
    /// </summary>
    [HttpPost("read-new-employee"), HasPermission(WebEventValue.UploadExcel, Operation.Read), NoActivityLog]   // preview only
    public async Task<IActionResult> ReadNewEmployee([FromBody] ReadNewEmployeeRequest request, CancellationToken ct)
    {
        try
        {
            var book = _store.Get(request.UploadId, Owner);
            var list = await _upload.ReadNewEmployeesAsync(book, request.WorkSheetName, Domain, await CompanyAsync(ct), ct);
            return Ok(new { count = list.Count, tabs = UploadExcelService.Tabs(list) });
        }
        catch (UploadExcelException ex) { return Refused(ex); }
    }

    // ---- save ------------------------------------------------------------------------------------------------------------------------------------

    public record SaveRequest(string UploadId);

    /// <summary>
    /// SaveData: writes the lines that were read last (only the lines of employees of the company) in one transaction; the audit log records every changed value. 200 { saved, count }; 400 { message:
    /// "Error: …" } and nothing is saved when one line fails. The page's lines are not posted back: the server saves what it read.
    /// </summary>
    [HttpPost("save"), HasPermission(WebEventValue.UploadExcel, Operation.Save)]
    public async Task<IActionResult> Save([FromBody] SaveRequest request, CancellationToken ct)
    {
        try
        {
            var count = await _upload.SaveAsync(_store.Get(request.UploadId, Owner), Domain, await CompanyAsync(ct), UserName, ct);
            return Ok(new { saved = true, count });
        }
        catch (UploadExcelException ex) { return Refused(ex); }
    }

    /// <summary>SaveNewEmployee: writes the employees that were read last (insert, or overwrite an existing code) with an 'A' audit row each, in one transaction. 200 { saved, count }; 400 { message } and nothing saved on an error.</summary>
    [HttpPost("save-new-employee"), HasPermission(WebEventValue.UploadExcel, Operation.Save)]
    public async Task<IActionResult> SaveNewEmployee([FromBody] SaveRequest request, CancellationToken ct)
    {
        try
        {
            var count = await _upload.SaveNewEmployeesAsync(_store.Get(request.UploadId, Owner), Domain, UserName, ct);
            return Ok(new { saved = true, count });
        }
        catch (UploadExcelException ex) { return Refused(ex); }
    }
}
