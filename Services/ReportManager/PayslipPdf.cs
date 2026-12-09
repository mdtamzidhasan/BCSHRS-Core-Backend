using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BCSHRS.Services.ReportManager;

/// <summary>One page of a payslip PDF: the payslip, or the legacy message that replaces it (the scope print put the message into the page).</summary>
public record PayslipPage(MemberReportService.PayslipData? Data, string? Message = null);

/// <summary>
/// The payslip as a tagged PDF (PDF/UA), drawn in the LEGACY layout (see <see cref="LegacyPdfStyle"/>): the figures and wording are the HTML page's (<see cref="MemberReportService.PayslipData"/> is the
/// one source). The header follows the legacy builder: the member page (CreateResponsivePaySlipPrint) = logo, centred title, date in the right third; the admin page (CreateResponsivePaySlip, isMember = false) =
/// CONFIDENTIAL, and for GIZ a left aligned block with a small logo, for HSBCBD no CONFIDENTIAL and the date in the right third, otherwise the date directly under the centred title.
/// The space of the logo stays on the left; a company without a logo file shows the text alternative of the logo there (the legacy showed the browser's broken-image alt text).
/// The grids are as tight as the legacy ones (no cell padding of the bootstrap .table class), earnings and deductions are ONE grid with grey header rows, then the "Net Payable" line, the amount in
/// words, the payment table, the blank lines the legacy put before the footer of a short payslip, and the footer note.
/// QuestPDF Community licence (free below USD 1M yearly revenue) — see docs/MIGRATION-STEPS.md.
/// </summary>
public static class PayslipPdf
{
    public static byte[] Create(MemberReportService.PayslipData data, byte[]? logo, bool admin = false) => CreateMany([new PayslipPage(data)], logo, admin);

    /// <summary>One page per payslip (the "Print" of a scope). A page without data carries the message.</summary>
    public static byte[] CreateMany(IReadOnlyList<PayslipPage> pages, byte[]? logo, bool admin = false)
    {
        LegacyPdfStyle.Init();
        var first = pages.Select(p => p.Data).FirstOrDefault(d => d is not null);
        var document = Document.Create(container =>
        {
            foreach (var p in pages)
                container.Page(page =>
                {
                    LegacyPdfStyle.Page(page);
                    page.Content().SemanticLanguage("en-US").Element(c =>
                    {
                        if (p.Data is null) c.SemanticParagraph().Text(p.Message ?? "");
                        else Slip(c, p.Data, logo, admin);
                    });
                });
        });
        var title = pages.Count == 1 && first is not null ? $"Payslip {first.MonthName}, {first.Year} - {first.Item.EmployeeName}" : first is not null ? $"Payslips {first.MonthName}, {first.Year}" : "Payslip";
        return LegacyPdfStyle.Describe(document, title, first?.Item.CompanyName ?? "BCSHRS", "Payslip").GeneratePdf();
    }

    private static string Date(MemberReportService.PayslipData d) => $"Date: {d.Item.PayDate.ToString("MMMM dd, yyyy", MemberReportService.Us)}";
    private static string MonthYear(MemberReportService.PayslipData d) => $"{d.MonthName}, {d.Year}";

    /// <summary>The logo, or — when the company has no logo file — its text alternative, so the reserved space is never an empty hole (WCAG 1.1.1).</summary>
    private static void Logo(IContainer c, MemberReportService.PayslipData d, byte[]? logo, bool giz)
    {
        var alt = $"{d.Item.CompanyName} logo";
        if (logo is { Length: > 0 }) c.MaxHeight(giz ? 40 : 100).SemanticImage(alt).Image(logo).FitArea();
        else c.SemanticParagraph().Text(alt);
    }

    /// <summary>The company name (large, bold), "Payslip", the month and, when asked, the date: the title block of every layout (lines as tight as the legacy &lt;br /&gt; lines).</summary>
    private static void Title(IContainer c, MemberReportService.PayslipData d, bool centre, bool withDate)
    {
        c.Column(col =>
        {
            col.Item().Element(x => centre ? x.AlignCenter() : x).SemanticHeading1().Text(d.Item.CompanyName).FontSize(LegacyPdfStyle.Large).Bold();
            col.Item().Element(x => centre ? x.AlignCenter() : x).SemanticHeading2().Text("Payslip");
            col.Item().Element(x => centre ? x.AlignCenter() : x).SemanticParagraph().Text(MonthYear(d));
            if (withDate) col.Item().Element(x => centre ? x.AlignCenter() : x).SemanticParagraph().Text(Date(d));
        });
    }

    private static void Slip(IContainer container, MemberReportService.PayslipData d, byte[]? logo, bool admin)
    {
        var item = d.Item;
        var giz = item.CompanyCode.Equals("GIZ", StringComparison.OrdinalIgnoreCase);
        var hsbc = item.CompanyCode.Equals("HSBCBD", StringComparison.OrdinalIgnoreCase);
        const float side = 85f;                                             // col-xs-2 of the legacy grid

        container.Column(col =>
        {
            col.Spacing(LegacyPdfStyle.RowGap);

            // ---- header (the legacy builders) --------------------------------------------------------------------------------------------------------
            if (admin && giz)
            {
                col.Item().Row(r =>
                {
                    r.ConstantItem(side).Element(x => Logo(x, d, logo, true));
                    r.RelativeItem().AlignMiddle().SemanticParagraph().Text("CONFIDENTIAL").FontSize(LegacyPdfStyle.Large).Bold();
                });
                col.Item().Row(r => { r.ConstantItem(side); r.RelativeItem().Element(x => Title(x, d, false, true)); });      // title and date have no gap between them
            }
            else if (admin && !hsbc)
            {
                col.Item().Row(r =>
                {
                    r.ConstantItem(100).Element(x => Logo(x, d, logo, false));
                    r.RelativeItem().Element(x => Title(x, d, true, true));
                    r.ConstantItem(100).AlignRight().SemanticParagraph().Text("CONFIDENTIAL").FontSize(LegacyPdfStyle.Large).Bold();
                });
            }
            else
            {
                // member page (every company but GIZ: the same layout) and the admin page of HSBCBD: logo, centred title, the date in the right third
                col.Item().Row(r =>
                {
                    r.ConstantItem(100).Element(x => Logo(x, d, logo, giz && !admin));
                    if (giz && !admin) r.RelativeItem().Text("");
                    else r.RelativeItem().Element(x => Title(x, d, true, false));
                    r.ConstantItem(100);
                });
                if (giz && !admin) col.Item().Element(x => Title(x, d, true, false));
                col.Item().Row(r => { r.RelativeItem(2); r.RelativeItem(1).SemanticParagraph().Text(Date(d)); });
            }

            // ---- the employee ------------------------------------------------------------------------------------------------------------------------
            col.Item().SemanticTable().Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(1.3f); c.RelativeColumn(2f); c.RelativeColumn(1.5f); c.RelativeColumn(2f); });
                IContainer Cell(IContainer c) => c.BorderBottom(LegacyPdfStyle.LineWidth).BorderColor(LegacyPdfStyle.Line).PaddingVertical(LegacyPdfStyle.CellPadTall).PaddingHorizontal(LegacyPdfStyle.CellPad);
                void Row(string a, string av, string b, string bv)
                {
                    t.Cell().SemanticHorizontalHeader().Element(Cell).Text(a);
                    t.Cell().Element(Cell).Text(": " + av);
                    t.Cell().Element(Cell).Text(b);
                    t.Cell().Element(Cell).Text(": " + bv);
                }
                Row("Employee Code", item.EmployeeCode, "Employee Name", item.EmployeeName);
                Row("Designation", item.Designation, "Joining Date", item.DateOfJoining.ToString("MMMM dd,yyyy", MemberReportService.Us));
                // the TIN row has two empty cells in the legacy; empty cells are not tagged by the PDF library (PDF/UA 7.2-43: rows of different width), so the value spans the three columns
                t.Cell().SemanticHorizontalHeader().Element(Cell).Text("TIN");
                t.Cell().ColumnSpan(3).Element(Cell).Text(": " + item.Tin);
            });

            col.Item().SemanticParagraph().Text("Component wise breakdown: ");

            // ---- earnings and deductions: ONE grid, as the legacy -------------------------------------------------------------------------------------
            col.Item().SemanticTable().Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(1.58f); c.RelativeColumn(1f); });                       // the legacy auto widths: about 61 % / 39 %
                void Head(string left)
                {
                    t.Cell().SemanticHorizontalHeader().Element(LegacyPdfStyle.HeaderCell).Text(left).FontSize(LegacyPdfStyle.Large).Bold();
                    t.Cell().SemanticHorizontalHeader().Element(LegacyPdfStyle.HeaderCell).AlignRight().Text(item.Currency).FontSize(LegacyPdfStyle.Large).Bold();
                }
                void Lines(List<(string Name, decimal Amount)> lines)
                {
                    foreach (var l in lines)
                    {
                        t.Cell().Element(LegacyPdfStyle.BodyCell).Text(l.Name);
                        t.Cell().Element(LegacyPdfStyle.BodyCell).AlignRight().Text(MemberReportService.Money(l.Amount) + " ");
                    }
                }
                void Total(string label, decimal amount)
                {
                    t.Cell().Element(LegacyPdfStyle.BodyCell).AlignRight().Text(label).Bold();
                    t.Cell().Element(LegacyPdfStyle.BodyCell).AlignRight().Text(MemberReportService.Money(amount)).Bold();
                }
                Head("Earnings");
                Lines(d.Earnings);
                Total("Total Earnings:", d.TotalEarnings);
                Head("Deduction");
                Lines(d.Deductions);
                Total("Total Deduction:", d.TotalDeduction);
            });

            // ---- net, words, payment, footer -----------------------------------------------------------------------------------------------------------
            col.Item().Row(r =>
            {
                r.RelativeItem(4).SemanticParagraph().Text("Net Payable").Bold();
                r.RelativeItem(8).SemanticParagraph().Text(":  " + MemberReportService.Money(d.Net)).Bold();
            });
            col.Item().SemanticParagraph().Text($"[In words: {item.Currency} {d.NetInWords} Only]");

            // the grey "Payment Information" bar is a heading over the table (a header cell spanning two columns is not tagged as a span: PDF/UA 7.2-43)
            col.Item().Column(pay =>
            {
                pay.Item().Element(LegacyPdfStyle.HeaderCell).SemanticHeading3().Text("Payment Information").FontSize(LegacyPdfStyle.Large).Bold();
                pay.Item().SemanticTable().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(1f); c.RelativeColumn(1.75f); });                       // the legacy auto widths: about 36 % / 64 %
                    t.Cell().SemanticHorizontalHeader().Element(LegacyPdfStyle.BodyCell).Text("Bank Acc. No.");
                    t.Cell().SemanticHorizontalHeader().Element(LegacyPdfStyle.BodyCell).AlignRight().Text($"Amount Transferred {item.Currency} ");
                    foreach (var b in d.Banks)
                    {
                        t.Cell().Element(LegacyPdfStyle.BodyCell).Text(b.Account);
                        t.Cell().Element(LegacyPdfStyle.BodyCell).AlignRight().Text(MemberReportService.Money(b.Amount) + " ");
                    }
                });
            });

            // the legacy pushed the footer down on a short payslip: 2 blank rows when there are 4 earning lines or fewer, one more when there are 5 or fewer
            var blank = (d.Earnings.Count <= 4 ? 2 : 0) + (d.Earnings.Count <= 5 ? 1 : 0);
            for (var i = 0; i < blank; i++) col.Item().Height(LegacyPdfStyle.Body * 1.2f);

            col.Item().SemanticParagraph().Text("[Software generated Payslip - Signature is not required]");
        });
    }
}
