using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BCSHRS.Services.ReportManager;

/// <summary>
/// The look of the legacy report pages (Member/Employer.aspx + EmployeeUI): the legacy "Save as PDF" was a screenshot of the report HTML rendered with bootstrap 3.3 and assets/css/modal.css —
/// Tahoma, 14 px bold "large" lines, <c>.tableHeader</c> cells (bold, grey #D3D3D3), <c>table-bordered</c> grids with #ddd lines, row spacing of 15 px, grey rule lines. The PDF made on the server
/// (QuestPDF) draws the same, so the preview, the print and the downloaded file are one and the same document. Sizes are the legacy px converted to points and raised a little so the body text stays
/// at 10 pt (the legacy 12 px = 9 pt was below the accessibility minimum).
/// Tahoma is a licensed font: it is used when it is installed on the server (Windows: C:\Windows\Fonts\tahoma.ttf); otherwise the bundled Lato is used.
/// </summary>
public static class LegacyPdfStyle
{
    public const float Body = 10f;               // .small / .modal-body 12 px
    public const float Large = 11.5f;            // .large / .tableHeader 14 px
    public const float Heading = 13.5f;          // bootstrap h4 18 px
    public const float RowGap = 11f;             // .row { margin-top: 15px }
    public const float CellPad = 3.75f;          // .table-condensed 5 px
    public const float CellPadTall = 6f;         // modal.css .table > tbody > tr > td 8 px
    public const float TightV = 0.75f;           // a table WITHOUT the bootstrap .table class: the browser default td padding of 1 px
    public const float TightH = 1.5f;
    public const float LineWidth = 0.75f;
    public const string Grey = "#D3D3D3";        // .tableHeader background
    public const string Line = "#DDDDDD";        // bootstrap table border
    public const string Rule = "#EEEEEE";        // bootstrap hr

    private static readonly object Gate = new();
    private static string? _family;

    /// <summary>Sets the QuestPDF licence and registers the font; call it before Document.Create (the licence is checked there).</summary>
    public static void Init() => _ = Family;

    /// <summary>The font family of the pages: Tahoma when installed, else Lato (bundled with QuestPDF). Registers the Tahoma files once.</summary>
    public static string Family
    {
        get
        {
            lock (Gate)
            {
                if (_family is not null) return _family;
                QuestPDF.Settings.License = LicenseType.Community;
                _family = "Lato";
                foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "/usr/share/fonts/truetype/msttcorefonts", "/usr/share/fonts/truetype/tahoma" })
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    var regular = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "tahoma.ttf", SearchOption.TopDirectoryOnly).FirstOrDefault() ?? Directory.EnumerateFiles(dir, "Tahoma.ttf", SearchOption.TopDirectoryOnly).FirstOrDefault() : null;
                    var bold = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "tahomabd.ttf", SearchOption.TopDirectoryOnly).FirstOrDefault() ?? Directory.EnumerateFiles(dir, "Tahoma-Bold.ttf", SearchOption.TopDirectoryOnly).FirstOrDefault() : null;
                    if (regular is null || bold is null) continue;
                    try { FontManager.RegisterFontFromFile(regular); FontManager.RegisterFontFromFile(bold); _family = "Tahoma"; break; }
                    catch (Exception) { /* a font QuestPDF cannot read: keep Lato */ }
                }
                return _family;
            }
        }
    }

    /// <summary>The page defaults of every report page: A4, 36 pt margin, the legacy font, black on white.</summary>
    public static void Page(PageDescriptor page)
    {
        page.Size(QuestPDF.Helpers.PageSizes.A4);
        page.Margin(36);
        page.DefaultTextStyle(t => t.FontFamily(Family).FontSize(Body).FontColor("#000000"));
    }

    /// <summary>A <c>.tableHeader</c> cell: bold, grey, bordered.</summary>
    public static IContainer HeaderCell(IContainer c) => c.Border(LineWidth).BorderColor(Line).Background(Grey).PaddingVertical(TightV).PaddingHorizontal(TightH);

    /// <summary>A cell of a <c>table-bordered table-condensed</c> table.</summary>
    public static IContainer BodyCell(IContainer c) => c.Border(LineWidth).BorderColor(Line).PaddingVertical(TightV).PaddingHorizontal(TightH);

    /// <summary>The metadata of a report PDF (title, author, language) and the PDF/UA marker.</summary>
    public static Document Describe(Document document, string title, string author, string subject)
    {
        document.WithMetadata(new DocumentMetadata { Title = title, Author = author, Subject = subject, Language = "en-US", CreationDate = DateTimeOffset.UtcNow });
        document.WithSettings(new DocumentSettings { PDFUA_Conformance = PDFUA_Conformance.PDFUA_1 });
        return document;
    }
}
