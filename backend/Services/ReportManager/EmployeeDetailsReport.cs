using System.Data;
using System.Net;
using System.Text;
using Microsoft.Data.SqlClient;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BCSHRS.Services.ReportManager;

/// <summary>The fields of EmployeeDetails that the "Personal Details" report and the employee lookup use (SP user_SelectEmployeeDetailsSingleItem).</summary>
public record EmployeeDetailsInfo(string CompanyName, string EmployeeCode, string EmployeeName, string EmployeeDesignation, string Department, string EmployeeCategory,
    string Grade, string GradeStep, string Band, string Level, DateTime BirthDate, DateTime JoinDate, string FatherName, string MotherName, string CurrentAddress, string PermanentAddress,
    string Gender = "", string ResidentStatus = "", string Bangladeshi = "", string Mobile = "", long TaxSlabType = 0, string TaxArea = "", string CompanyCode = "", string TIN = "", string Currency = "");

/// <summary>
/// Step 7.2 / A2: the Employee Details ("Personal Details") report — the member button (EmployeeDetail2) and the admin button (EmployeeDetail1, single employee or a scope).
/// Legacy: ReportManager.GetEmployeeDetails (EmployeeDB.GetItem) + ReportManager.CreateEmployeeDetails.
/// </summary>
public partial class MemberReportService
{
    public const string NoDetailsFound = "No data found.";

    /// <summary>EmployeeDB.GetItem: the first row of the SP, null when the employee does not exist. A NULL column is read as empty (the legacy GetString threw).</summary>
    public async Task<EmployeeDetailsInfo?> EmployeeDetailsAsync(string domain, string companyCode, string employeeCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("user_SelectEmployeeDetailsSingleItem", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@company_code", companyCode);
        cmd.Parameters.AddWithValue("@employee_code", employeeCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        DateTime D(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? DateTime.MinValue : r.GetDateTime(o); }
        return new EmployeeDetailsInfo(S("cname"), S("code"), S("ename"), S("desig"), S("dept"), S("emp_cat"), S("grade"), S("grade_step"), S("plan_class"), S("rmk"),
            D("birth_date"), D("join_date"), S("father"), S("mother"), S("addr"), S("addr_perm"), S("gender"), S("res_status"), S("bangladeshi"), S("mobile").Trim(),
            r.IsDBNull(r.GetOrdinal("tax_slab_type_id")) ? 0 : Convert.ToInt64(r["tax_slab_type_id"]), S("tax_area"), S("company_code"), S("TIN"), S("currency"));
    }

    private static string ShortDate(DateTime d) => d.ToString("M/d/yyyy", Us);                  // ToShortDateString in the fixed en-US culture

    /// <summary>The designation is "title:more": only the part before the first colon is shown.</summary>
    private static string Title(string designation) => designation.Split(':')[0];

    /// <summary>The label / value lines of the report. <paramref name="giz"/>: the legacy tested Session["UserCompanyInfo"].CompanyCode == "GIZ" — the ADMIN session (a member page has none, so a member never gets the GIZ lines).</summary>
    public static List<(string Label, string Value)> EmployeeDetailLines(EmployeeDetailsInfo d, bool giz)
    {
        var lines = new List<(string, string)>
        {
            ("Employee ID", d.EmployeeCode), ("Employee Name", d.EmployeeName), ("Designation", Title(d.EmployeeDesignation)), ("Department", d.Department), ("Category", d.EmployeeCategory),
        };
        if (giz) lines.Add(("Band", d.Grade));
        else { lines.Add(("Grade", d.Grade)); lines.Add(("Step", d.GradeStep)); lines.Add(("Band", d.Band)); }
        lines.Add(("Level", d.Level));
        lines.Add(("Birth Date", ShortDate(d.BirthDate)));
        lines.Add(("Joining Date", ShortDate(d.JoinDate)));
        lines.Add(("Father's Name", d.FatherName));
        lines.Add(("Mother's Name", d.MotherName));
        lines.Add(("Current Address", d.CurrentAddress));
        lines.Add(("Permanent Add.", d.PermanentAddress));
        return lines;
    }

    /// <summary>CreateEmployeeDetails as accessible HTML: a heading, a table with row headers (the value keeps its leading colon, as the legacy text).</summary>
    public static string EmployeeDetailsHtml(EmployeeDetailsInfo d, bool giz)
    {
        var h = new StringBuilder();
        h.Append("<article class=\"employee-details\" lang=\"en\">");
        h.Append($"<header><h3>{E(d.CompanyName)}</h3><p>Personal Details</p></header>");
        h.Append("<table class=\"employee-details-table\"><caption class=\"sr-only\">Personal details</caption><tbody>");
        foreach (var (label, value) in EmployeeDetailLines(d, giz))
            h.Append($"<tr><th scope=\"row\">{E(label)}</th><td>:{E(value)}</td></tr>");
        h.Append("</tbody></table></article>");
        return h.ToString();
    }

    /// <summary>The same report as a tagged PDF (PDF/UA) in the legacy layout.</summary>
    public static byte[] EmployeeDetailsPdf(EmployeeDetailsInfo d, bool giz) => EmployeeDetailsPdf([d], giz);

    /// <summary>
    /// One PDF with a page per employee (the "Print" of a scope), drawn as the legacy page (see <see cref="LegacyPdfStyle"/>): the company name as an h4 (centred), "Personal Details", a grey rule, then one line
    /// per field with the label in the left quarter and <c>:value</c> in the rest; 15 px between the lines. An employee without data gets the legacy text "No data found.".
    /// </summary>
    public static byte[] EmployeeDetailsPdf(IReadOnlyList<EmployeeDetailsInfo?> employees, bool giz)
    {
        LegacyPdfStyle.Init();
        var document = Document.Create(container =>
        {
            foreach (var d in employees)
                container.Page(page =>
                {
                    LegacyPdfStyle.Page(page);
                    page.Content().SemanticLanguage("en-US").Column(col =>
                    {
                        col.Spacing(LegacyPdfStyle.RowGap);
                        if (d is null) { col.Item().SemanticParagraph().Text(NoDetailsFound); return; }
                        col.Item().SemanticHeading1().AlignCenter().Text(d.CompanyName).FontSize(LegacyPdfStyle.Heading);
                        col.Item().SemanticHeading2().AlignCenter().Text("Personal Details");
                        col.Item().LineHorizontal(LegacyPdfStyle.LineWidth).LineColor(LegacyPdfStyle.Rule);
                        col.Item().SemanticTable().Table(t =>
                        {
                            t.ColumnsDefinition(c => { c.RelativeColumn(1); c.RelativeColumn(3); });
                            foreach (var (label, value) in EmployeeDetailLines(d, giz))
                            {
                                t.Cell().SemanticHorizontalHeader().PaddingBottom(LegacyPdfStyle.RowGap).Text(label);
                                t.Cell().PaddingBottom(LegacyPdfStyle.RowGap).Text(":" + value);
                            }
                        });
                    });
                });
        });
        var first = employees.FirstOrDefault(e => e is not null);
        return LegacyPdfStyle.Describe(document,
            employees.Count == 1 && first is not null ? $"Personal Details - {first.EmployeeName}" : "Personal Details", first?.CompanyName ?? "BCSHRS", "Employee Details").GeneratePdf();
    }

    /// <summary>
    /// EmployeeDetail2 (member): the details of the signed-in member. "No data found." when the employee row is missing. The GIZ lines are never shown to a member (see <see cref="EmployeeDetailLines"/>).
    /// </summary>
    public async Task<MemberReportResult> MemberEmployeeDetailsAsync(MemberContext who, CancellationToken ct)
    {
        var d = await EmployeeDetailsAsync(who.Domain, who.CompanyCode, who.EmployeeCode, ct);
        return d is null ? new MemberReportResult(NoDetailsFound, true) : new MemberReportResult(EmployeeDetailsHtml(d, giz: false));
    }

    /// <summary>EmployeeDetail1 (admin, one employee of the admin's company): "No data found." when the employee does not exist; the GIZ lines when the admin's company is GIZ.</summary>
    public async Task<MemberReportResult> AdminEmployeeDetailsAsync(string domain, string companyCode, string employeeCode, CancellationToken ct)
    {
        var d = await EmployeeDetailsAsync(domain, companyCode, employeeCode, ct);
        return d is null ? new MemberReportResult(NoDetailsFound, true) : new MemberReportResult(EmployeeDetailsHtml(d, IsGiz(companyCode)));
    }

    public static bool IsGiz(string companyCode) => companyCode.ToUpperInvariant() == "GIZ";
}
