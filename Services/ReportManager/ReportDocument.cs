using System.Net;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BCSHRS.Services.ReportManager;

/// <summary>
/// A report of the legacy "table with 12 columns" kind (tax computation, certificates ...) as data: the builders of the reports fill it with the legacy text and numbers, and two renderers draw it — accessible
/// HTML and a tagged PDF in the legacy look (<see cref="LegacyPdfStyle"/>). One model, so the page and the file always show the same lines.
/// </summary>
public abstract record DocBlock;

/// <summary>The centred bold heading line. <paramref name="Visible"/> = false: the legacy page had none; screen readers get it (HTML) and the PDF skips it. <paramref name="Lines"/> = bold centred lines under the title ("Income Year:2014-2015"), shown with a visible title only.</summary>
public sealed record DocTitle(string Text, bool Visible = true, IReadOnlyList<string>? Lines = null) : DocBlock;

/// <summary>Empty vertical space of <paramref name="Lines"/> text lines (the legacy blank rows, e.g. the room for a signature). Not read by assistive technology.</summary>
public sealed record DocSpace(int Lines = 1) : DocBlock;

/// <summary>The employee block: rows of two label / value pairs (the legacy printed ":&amp;nbsp;" before a value). A row whose second pair is null has the value spread over the rest of the row.</summary>
public sealed record DocInfo(IReadOnlyList<(string Label, string Value, string? Label2, string? Value2)> Rows, string Caption) : DocBlock;

/// <summary>A numbered heading line of the 12-column layout ("1) Salary Breakdown:"), bold or not.</summary>
public sealed record DocHeading(string Text, bool Bold = false) : DocBlock;

/// <summary>One cell of a total row: its text and how many columns it spans (the legacy left cells empty; the spans replace the empty cells, which a tagged PDF cannot hold).</summary>
public sealed record DocCell(string Text, int Span = 1);

/// <summary>
/// The bordered, striped grid. <paramref name="Right"/> = right aligned columns (numbers); <paramref name="RowHeader"/> = the column whose cell names the row (for assistive technology), or -1.
/// <paramref name="Total"/> = the last row (its first cell is right aligned).
/// </summary>
public sealed record DocGrid(string Caption, IReadOnlyList<string> Headers, IReadOnlyList<bool> Right, IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<DocCell>? Total = null, int RowHeader = -1,
    IReadOnlyList<float>? Widths = null) : DocBlock;

/// <summary>A line with an amount at the right: "3) Total  Income BDT: ... 1,234.00". <paramref name="Indent"/> 1 = the legacy 2 + 6 + 2 + 2 column rows (amount in the middle), 0 = label 10 + amount 2.
/// <paramref name="Underline"/> = the amount has a rule under it. <paramref name="LabelVisible"/> false = no printed label (the legacy had an empty cell); screen readers get <paramref name="Label"/>.</summary>
public sealed record DocAmount(string Label, string Amount, bool Bold = false, int Indent = 0, bool Underline = false, bool LabelVisible = true);

/// <summary>Consecutive amount lines.</summary>
public sealed record DocAmounts(IReadOnlyList<DocAmount> Lines, string Caption) : DocBlock;

/// <summary>The legacy &lt;hr&gt;.</summary>
public sealed record DocRule : DocBlock;

/// <summary>A plain message that stands where a report would be (the scope print puts the legacy message of an employee into its page). <paramref name="Center"/> = the legacy centred text row (the PF certificate footer), <paramref name="Right"/> = text at the right (the date, "Processed by").</summary>
public sealed record DocMessage(string Text, bool Center = false, bool Right = false) : DocBlock;

/// <summary>
/// The legacy header row: the company logo at the left (2 of 12 columns), the company name (large) with lines under it in the middle (8 columns). A company without a logo file shows the text alternative of the logo
/// ("{company} logo") in the logo's place, so the reserved space is never an empty hole (WCAG 1.1.1). <paramref name="LogoUrl"/> is for the HTML, <paramref name="LogoBytes"/> for the PDF.
/// </summary>
public sealed record DocLogoHeader(string Company, IReadOnlyList<string> Lines, string? LogoUrl, byte[]? LogoBytes) : DocBlock;

public sealed record ReportDocument(string Title, string Company, string Subject, IReadOnlyList<DocBlock> Blocks);

public static class ReportDocumentHtml
{
    private static string E(string? t) => WebUtility.HtmlEncode(t ?? "");

    public static string Render(ReportDocument doc)
    {
        var h = new StringBuilder();
        h.Append("<article class=\"report-document\" lang=\"en\">");
        foreach (var b in doc.Blocks)
        {
            switch (b)
            {
                case DocTitle t:
                    h.Append(t.Visible ? $"<h3 style=\"text-align:center\">{E(t.Text)}</h3>" : $"<h3 class=\"sr-only\">{E(t.Text)}</h3>");
                    if (t.Visible && t.Lines is { Count: > 0 })
                        h.Append("<p style=\"text-align:center;font-weight:bold;margin:0 0 1em\">").Append(string.Join("<br />", t.Lines.Select(E))).Append("</p>");
                    break;
                case DocSpace s:
                    h.Append($"<div aria-hidden=\"true\" style=\"height:{s.Lines * 1.5}em\"></div>");
                    break;
                case DocInfo info:
                    h.Append($"<table class=\"report-info\"><caption class=\"sr-only\">{E(info.Caption)}</caption><tbody>");
                    foreach (var r in info.Rows)
                    {
                        h.Append($"<tr><th scope=\"row\">{E(r.Label)}</th>");
                        if (r.Label2 is null) h.Append($"<td colspan=\"3\">:&nbsp;{E(r.Value)}</td>");
                        else h.Append($"<td>:&nbsp;{E(r.Value)}</td><th scope=\"row\">{E(r.Label2)}</th><td>:&nbsp;{E(r.Value2)}</td>");
                        h.Append("</tr>");
                    }
                    h.Append("</tbody></table>");
                    break;
                case DocHeading hd:
                    h.Append($"<h4 style=\"font-size:1em;font-weight:{(hd.Bold ? "bold" : "normal")}\">{E(hd.Text)}</h4>");
                    break;
                case DocGrid g:
                    h.Append($"<table class=\"report-grid\"><caption class=\"sr-only\">{E(g.Caption)}</caption><thead><tr>");
                    for (var c = 0; c < g.Headers.Count; c++) h.Append($"<th scope=\"col\"{(g.Right[c] ? " style=\"text-align:right\"" : "")}>{E(g.Headers[c])}</th>");
                    h.Append("</tr></thead><tbody>");
                    foreach (var row in g.Rows)
                    {
                        h.Append("<tr>");
                        for (var c = 0; c < row.Count; c++)
                        {
                            var style = g.Right[c] ? " style=\"text-align:right\"" : "";
                            h.Append(c == g.RowHeader ? $"<th scope=\"row\"{style}>{E(row[c])}</th>" : $"<td{style}>{E(row[c])}</td>");
                        }
                        h.Append("</tr>");
                    }
                    if (g.Total is { } total)
                    {
                        h.Append("<tr>");
                        for (var c = 0; c < total.Count; c++)
                        {
                            var span = total[c].Span > 1 ? $" colspan=\"{total[c].Span}\"" : "";
                            h.Append(c == 0 ? $"<th scope=\"row\"{span} style=\"text-align:right\">{E(total[c].Text)}</th>" : $"<td{span} style=\"text-align:right\">{E(total[c].Text)}</td>");
                        }
                        h.Append("</tr>");
                    }
                    h.Append("</tbody></table>");
                    break;
                case DocAmounts a:
                    h.Append($"<table class=\"report-amounts\"><caption class=\"sr-only\">{E(a.Caption)}</caption><tbody>");
                    foreach (var l in a.Lines)
                    {
                        var pad = l.Indent > 0 ? " style=\"padding-left:2.5em;font-weight:" + (l.Bold ? "bold" : "normal") + "\"" : " style=\"font-weight:" + (l.Bold ? "bold" : "normal") + "\"";
                        var label = l.LabelVisible ? E(l.Label) : $"<span class=\"sr-only\">{E(l.Label)}</span>";
                        h.Append($"<tr><th scope=\"row\"{pad}>{label}</th><td style=\"text-align:right;font-weight:{(l.Bold ? "bold" : "normal")}{(l.Underline ? ";border-bottom:1px solid #000" : "")}\">{E(l.Amount)}</td></tr>");
                    }
                    h.Append("</tbody></table>");
                    break;
                case DocRule:
                    h.Append("<hr />");
                    break;
                case DocMessage m:
                    h.Append($"<p class=\"report-message\"{(m.Center ? " style=\"text-align:center\"" : m.Right ? " style=\"text-align:right\"" : "")}>{E(m.Text)}</p>");
                    break;
                case DocLogoHeader lh:
                    h.Append("<header class=\"report-header\" style=\"display:flex;align-items:center;gap:1em\">");
                    var alt = lh.Company + " logo";
                    h.Append(string.IsNullOrWhiteSpace(lh.LogoUrl) ? $"<p style=\"flex:0 0 8em;margin:0\">{E(alt)}</p>" : $"<img src=\"{E(lh.LogoUrl)}\" alt=\"{E(alt)}\" style=\"max-height:100px;max-width:100px\" />");
                    h.Append($"<div style=\"flex:1;text-align:center\"><h3 style=\"font-size:1.2em;margin:0\">{E(lh.Company)}</h3>");
                    foreach (var line in lh.Lines) h.Append($"<p style=\"margin:0\">{E(line)}</p>");
                    h.Append("</div></header>");
                    break;
            }
        }
        h.Append("</article>");
        return h.ToString();
    }
}

/// <summary>The tagged PDF (PDF/UA) of a <see cref="ReportDocument"/> in the legacy look: one page (or more) per document, the font and sizes of <see cref="LegacyPdfStyle"/>.</summary>
public static class ReportDocumentPdf
{
    private const float Small = LegacyPdfStyle.Body;                 // the legacy .tsmall 10 px, raised to the 10 pt minimum

    public static byte[] Create(ReportDocument doc) => CreateMany([doc]);

    public static byte[] CreateMany(IReadOnlyList<ReportDocument> docs)
    {
        LegacyPdfStyle.Init();
        var document = Document.Create(container =>
        {
            foreach (var d in docs)
                container.Page(page =>
                {
                    LegacyPdfStyle.Page(page);
                    var hasTitle = d.Blocks.OfType<DocTitle>().Any(t => t.Visible) || d.Blocks.OfType<DocLogoHeader>().Any();                               // without a title line the first heading level is 1 (PDF/UA 7.4.2)
                    page.Content().SemanticLanguage("en-US").Column(col => { col.Spacing(4); foreach (var b in d.Blocks) Draw(col, b, hasTitle); });
                });
        });
        var first = docs.Count > 0 ? docs[0] : null;
        return LegacyPdfStyle.Describe(document, docs.Count == 1 ? first!.Title : (first?.Subject ?? "Report") + "s", first?.Company ?? "BCSHRS", first?.Subject ?? "Report").GeneratePdf();
    }

    private static IContainer Cell(IContainer c) => c.Border(LegacyPdfStyle.LineWidth).BorderColor(LegacyPdfStyle.Line).PaddingVertical(1.5f).PaddingHorizontal(2);

    private static void Draw(ColumnDescriptor col, DocBlock block, bool hasTitle)
    {
        switch (block)
        {
            case DocTitle { Visible: true } t:
                col.Item().PaddingBottom(t.Lines is { Count: > 0 } ? 0 : 4).AlignCenter().SemanticHeading1().Text(t.Text).FontSize(LegacyPdfStyle.Large).Bold();
                foreach (var line in t.Lines ?? [])
                    col.Item().AlignCenter().SemanticParagraph().Text(line).FontSize(Small).Bold();
                break;
            case DocSpace s:
                col.Item().Height(s.Lines * 12);
                break;
            case DocInfo info:
                col.Item().SemanticTable().Table(t =>
                {
                    t.ColumnsDefinition(c => { c.RelativeColumn(1.3f); c.RelativeColumn(2f); c.RelativeColumn(1.3f); c.RelativeColumn(2f); });
                    IContainer Pad(IContainer c) => c.BorderBottom(LegacyPdfStyle.LineWidth).BorderColor(LegacyPdfStyle.Line).PaddingVertical(LegacyPdfStyle.CellPadTall).PaddingHorizontal(LegacyPdfStyle.CellPad);
                    foreach (var r in info.Rows)
                    {
                        t.Cell().SemanticHorizontalHeader().Element(Pad).Text(r.Label);
                        if (r.Label2 is null) t.Cell().ColumnSpan(3).Element(Pad).Text(": " + r.Value);
                        else
                        {
                            t.Cell().Element(Pad).Text(": " + r.Value);
                            t.Cell().SemanticHorizontalHeader().Element(Pad).Text(r.Label2);
                            t.Cell().Element(Pad).Text(": " + r.Value2);
                        }
                    }
                });
                break;
            case DocHeading hd:
                var heading = (hasTitle ? col.Item().PaddingTop(3).SemanticHeading2() : col.Item().PaddingTop(3).SemanticHeading1()).Text(hd.Text).FontSize(Small);
                if (hd.Bold) heading.Bold();
                break;
            case DocGrid g:
                col.Item().SemanticTable().Table(t =>
                {
                    t.ColumnsDefinition(c => { for (var i = 0; i < g.Headers.Count; i++) c.RelativeColumn(g.Widths is { } w && i < w.Count ? w[i] : 1f); });
                    t.Header(h =>
                    {
                        for (var i = 0; i < g.Headers.Count; i++)
                        {
                            var cell = h.Cell().SemanticHorizontalHeader().Element(Cell);
                            var text = g.Right[i] ? cell.AlignRight().Text(g.Headers[i]) : cell.Text(g.Headers[i]);
                            text.FontSize(Small).Bold();
                        }
                    });
                    var stripe = false;
                    foreach (var row in g.Rows)
                    {
                        stripe = !stripe;
                        for (var i = 0; i < row.Count; i++)
                        {
                            IContainer Striped(IContainer c) => stripe ? Cell(c).Background("#F9F9F9") : Cell(c);
                            var cell = i == g.RowHeader ? t.Cell().SemanticHorizontalHeader().Element(Striped) : t.Cell().Element(Striped);
                            (g.Right[i] ? cell.AlignRight() : cell).Text(row[i]);
                        }
                    }
                    if (g.Total is { } total)
                    {
                        stripe = !stripe;
                        for (var i = 0; i < total.Count; i++)
                        {
                            IContainer Striped(IContainer c) => stripe ? Cell(c).Background("#F9F9F9") : Cell(c);
                            var cell = i == 0 ? t.Cell().ColumnSpan((uint)total[i].Span).SemanticHorizontalHeader().Element(Striped) : t.Cell().ColumnSpan((uint)total[i].Span).Element(Striped);
                            cell.AlignRight().Text(total[i].Text);
                        }
                    }
                });
                break;
            case DocAmounts a:
                col.Item().Column(lines =>
                {
                    foreach (var l in a.Lines)
                    {
                        lines.Item().Row(r =>
                        {
                            // the legacy 12 columns: label 10 + amount 2, or (indent) 2 spare + label 6 + amount 2 + 2 spare
                            if (l.Indent > 0)
                            {
                                r.RelativeItem(2);
                                var lab = r.RelativeItem(6);
                                if (l.LabelVisible) LabelText(lab, l);
                                else lab.Text("");
                                AmountText(r.RelativeItem(2), l);
                                r.RelativeItem(2);
                            }
                            else
                            {
                                var lab = r.RelativeItem(10);
                                if (l.LabelVisible) LabelText(lab, l);
                                else lab.Text("");
                                AmountText(r.RelativeItem(2), l);
                            }
                        });
                    }
                });
                break;
            case DocMessage m:
                (m.Center ? col.Item().AlignCenter() : m.Right ? col.Item().AlignRight() : col.Item()).SemanticParagraph().Text(m.Text);
                break;
            case DocLogoHeader lh:
                col.Item().Row(r =>
                {
                    var alt = lh.Company + " logo";
                    var logo = r.ConstantItem(100);
                    if (lh.LogoBytes is { Length: > 0 }) logo.MaxHeight(100).SemanticImage(alt).Image(lh.LogoBytes).FitArea();
                    else logo.SemanticParagraph().Text(alt);
                    r.RelativeItem().Column(c =>
                    {
                        c.Item().AlignCenter().SemanticHeading1().Text(lh.Company).FontSize(LegacyPdfStyle.Large).Bold();
                        foreach (var line in lh.Lines) c.Item().AlignCenter().SemanticParagraph().Text(line);
                    });
                    r.ConstantItem(100);
                });
                break;
            case DocRule:
                col.Item().PaddingVertical(6).LineHorizontal(LegacyPdfStyle.LineWidth).LineColor(LegacyPdfStyle.Rule);
                break;
        }
    }

    private static void LabelText(IContainer c, DocAmount l)
    {
        var t = c.SemanticParagraph().Text(l.Label).FontSize(Small);
        if (l.Bold) t.Bold();
    }

    private static void AmountText(IContainer c, DocAmount l)
    {
        var box = l.Underline ? c.BorderBottom(LegacyPdfStyle.LineWidth).BorderColor("#000000") : c;
        var t = box.AlignRight().SemanticParagraph().Text(l.Amount).FontSize(Small);
        if (l.Bold) t.Bold();
    }
}
