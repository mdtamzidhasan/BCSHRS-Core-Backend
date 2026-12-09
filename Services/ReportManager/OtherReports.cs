using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.ReportManager;

/// <summary>A PDF that HR published for an employee (table tbl_EmployeePdf): the description, the date and the file the legacy linked to (<c>../Pdf/{employee}-{company}-{name}.pdf</c>).</summary>
public record EmployeePdfRow(int Id, string CompanyCode, string EmployeeCode, string EmployeeName, string Designation, string Description, string PdfUrl, int Published, DateTime EditedDate);

/// <summary>
/// Step 7.9 / A9: "Others  Reports" — the list of the PDF files HR published for an employee: member (PDFReport2 / GetPdfList()) and admin (PDFReport1 / GetPdfList(empCode)); the legacy page showed the list in a
/// window (SL, Description, Created Date, File Link) and each link opened the file in a new tab from the site's <c>Pdf</c> folder. Here the files are not a public folder: the list gives an id and the file is
/// served by an endpoint that checks who asks (see <c>PdfFolder</c>). The upload / delete of these files (EmployeePdfDB.Save / Delete) is a separate admin function and not part of this report.
/// </summary>
public partial class MemberReportService
{
    public const string NoPdfPermission = "Sorry, You have not enough permission to read PDF report data.";
    public const string NoPdfAccess = "You don't have access to view your other reports. Please contact your HR or payroll contact point at BCS.";
    public const string PdfNotAvailable = "Data not available.";
    public const string PdfNotAvailableAdmin = "Data not available .";                                  // the legacy admin page had a space before the full stop
    public const string PdfFileMissing = "The file is not available.";

    /// <summary>EmployeePdfDB.GetList (SP user_SelectEmployeePdfSelectList): the PUBLISHED PDFs of one employee, null when there are none.</summary>
    public async Task<List<EmployeePdfRow>?> PdfListAsync(string domain, string companyCode, string employeeCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectEmployeePdfSelectList", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@EmployeeCode", employeeCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<EmployeePdfRow>();
        while (await r.ReadAsync(ct)) list.Add(PdfRow(r));
        return list.Count == 0 ? null : list;
    }

    /// <summary>One published PDF of a company (of one employee when <paramref name="employeeCode"/> is given); null when there is none. New: the legacy had no such call, the file was a public URL.</summary>
    public async Task<EmployeePdfRow?> PdfRowAsync(string domain, string companyCode, int id, string? employeeCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT Id, CompanyCode, EmployeeCode, EmployeeName, Designation, Description, PdfUrl, Published, EditedDate FROM dbo.tbl_EmployeePdf WHERE Id = @id AND CompanyCode = @company AND Published = 1" +
            (employeeCode is null ? "" : " AND EmployeeCode = @employee"), conn);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@company", companyCode);
        if (employeeCode is not null) cmd.Parameters.AddWithValue("@employee", employeeCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? PdfRow(r) : null;
    }

    private static EmployeePdfRow PdfRow(SqlDataReader r)
    {
        var date = r.GetOrdinal("EditedDate");
        var published = r.GetOrdinal("Published");
        return new EmployeePdfRow(Convert.ToInt32(r["Id"], CultureInfo.InvariantCulture), Txt(r, "CompanyCode"), Txt(r, "EmployeeCode"), Txt(r, "EmployeeName"), Txt(r, "Designation"), Txt(r, "Description"), Txt(r, "PdfUrl"),
            r.IsDBNull(published) ? 0 : Convert.ToInt32(r[published], CultureInfo.InvariantCulture), r.IsDBNull(date) ? DateTime.MinValue : r.GetDateTime(date));
    }

    /// <summary>The "Created Date" column: the legacy script showed <c>EditedDate</c> as MM/dd/yyyy.</summary>
    public static string PdfDate(DateTime d) => d.ToString("MM/dd/yyyy", Us);

    /// <summary>
    /// The "File Link" text: the legacy script took the THIRD part of the address split at "-" ("../Pdf/61395089-NSN-Md. Shazzadur Rahman.pdf" gives "Md. Shazzadur Rahman.pdf"; a name with a dash is cut, an address with
    /// more parts than usual gives another part). An address with fewer than three parts printed the word "undefined"; here such a link shows the file name instead (a link needs a name).
    /// </summary>
    public static string PdfLinkText(string pdfUrl)
    {
        var parts = pdfUrl.Split('-');
        return parts.Length > 2 ? parts[2] : FileNameOf(pdfUrl);
    }

    private static string FileNameOf(string pdfUrl) => Path.GetFileName(pdfUrl.Replace('\\', '/'));

    /// <summary>The folder of the PDF files: <c>Reports:PdfFolder</c>, else <c>App_Data/Pdf</c> under the app. It is NOT served as static files: only the endpoints that check the caller hand a file out.</summary>
    public string PdfFolder(string contentRoot) => _config["Reports:PdfFolder"] is { Length: > 0 } p ? p : Path.Combine(contentRoot, "App_Data", "Pdf");

    /// <summary>
    /// The file of a row inside <paramref name="folder"/>: only the file NAME of the stored address counts (the legacy "../Pdf/" prefix, any other folder part or "..\" is dropped), it must be a .pdf and exist.
    /// Null otherwise — an address can never lead out of the folder.
    /// </summary>
    public static string? ResolvePdfFile(string folder, string pdfUrl)
    {
        var name = FileNameOf(pdfUrl);
        if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var root = Path.GetFullPath(folder);
        var file = Path.GetFullPath(Path.Combine(root, name));
        return file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && File.Exists(file) ? file : null;
    }
}
