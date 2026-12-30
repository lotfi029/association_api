using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace BuildingBlocks.Documents;

/// <summary>A report for the Excel export: its title, the information rows under the band (filters, who exported it, when)
/// and the table rows - the rows of the report's own CSV (<see cref="CsvTable"/>).</summary>
public sealed record XlsxReport(string Title, IReadOnlyList<(string Key, string Value)> Meta, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>EXP-C (theme «الإطار», owner pick 2026-12-30): one right-to-left sheet, no grid lines and no filled cell, so the
/// watermark shows through all of it. Rows 1-2 are the letterhead (LH) - the organisation's Arabic name on the right half and
/// its English name on the left, then the ministry and registration line in both languages; a double teal line; the report
/// title in navy; then the information rows (label grey, value navy bold), a blank row and the table: ruled, its header in navy
/// bold over a double navy line (numbers are real numbers), a total row in navy bold under one. A CSV with several parts (separated by an empty
/// line) gives several tables, each with its own header; a part whose first row is a single cell gets it as its title.
/// The watermark is the «رواد» lettering, faded (<see cref="LogoWatermark"/>): the sheet background on screen, and - Excel never
/// prints a background - a picture in the printed page's header, which Excel draws behind the cells of every page. The rest of
/// the printed header is the letterhead: English lines left, Arabic lines right. The first table's header row is frozen, filtered and repeated on every printed page; the
/// footer prints «سري — للاستخدام الداخلي» and «X / Y» (two sections: Arabic text and page numbers in one section mix their order). Text is never a formula: every text cell is an inline string, and
/// the CSV formula guard's leading apostrophe is dropped.</summary>
public static partial class XlsxDocumentRenderer
{
    private const string SheetName = "التقرير";
    private const string ConfidentialLine = "سري — للاستخدام الداخلي";

    // cellXfs indexes - the order of Styles() below.
    private const uint SBandName = 1, SLine = 3, SMetaKey = 5, SMetaValue = 6,
        SHeader = 7, SText = 8, SNumber = 9, STotalText = 10, STotalNumber = 11, SSection = 12,
        SBandLatin = 13, SBandSubAr = 14, SBandSubLatin = 15, STitle = 16;

    private static readonly string[] TotalWords = ["الإجمالي", "المجموع", "الإجمالي العام", "إجمالي"];

    public static byte[] Render(XlsxReport report, OrganizationBranding branding)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(branding);

        List<Block> blocks = Blocks(report.Rows);
        int columns = Math.Max(2, report.Rows.Count == 0 ? 0 : report.Rows.Max(r => r.Count));

        using var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            WorkbookPart workbookPart = doc.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            WorkbookStylesPart styles = workbookPart.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = Styles();

            WorksheetPart sheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            var merges = new List<string>();
            double[] widths = new double[columns];
            uint r = 0;

            // Rows 1-2: the letterhead (LH) - the Arabic name on the right half, the English name on the left half; under it
            // the ministry and the registration line in the same two languages.
            int split = columns >= 4 ? columns / 2 : 1;
            void BandRow(double height, string right, string left, uint rightStyle, uint leftStyle)
            {
                Row row = NewRow(++r, height);
                row.Append(TextCell(1, r, right, rightStyle));
                for (int c = 2; c <= split; c++)
                {
                    row.Append(StyleCell(c, r, rightStyle));
                }

                row.Append(TextCell(split + 1, r, left, leftStyle));
                for (int c = split + 2; c <= columns; c++)
                {
                    row.Append(StyleCell(c, r, leftStyle));
                }

                data.Append(row);
                Merge(merges, 1, split, r);
                Merge(merges, split + 1, columns, r);
            }

            BandRow(30, branding.NameAr, branding.NameLatin ?? string.Empty, SBandName, SBandLatin);
            string[] subArLines = [.. branding.ArabicLines.Where(l => l != branding.NameAr)];
            string[] subLatinLines = [.. branding.LatinLines.Where(l => l != branding.NameLatin)];
            int subLines = Math.Max(subArLines.Length, subLatinLines.Length);
            if (subLines > 0)
            {
                // One line each (ministry, registration), wrapped in the cell - joined on one line they overflowed into
                // the other language's half on a narrow report.
                BandRow(14 * subLines + 4, string.Join('\n', subArLines), string.Join('\n', subLatinLines), SBandSubAr, SBandSubLatin);
            }

            // Each half of the band must be wide enough for its own text: widen the half's columns evenly when the data
            // columns alone are narrower than the longest band line (bold 14pt name ≈ 1.35 width units a character).
            void FitHalf(int from, int to, double needed)
            {
                int count = to - from + 1;
                double have = 0;
                for (int c = from; c <= to; c++)
                {
                    have += Math.Clamp(widths[c] + 3, 9, 60);
                }

                if (have >= needed)
                {
                    return;
                }

                double extra = (needed - have) / count;
                for (int c = from; c <= to; c++)
                {
                    widths[c] += extra;
                }
            }

            double Need(string name, string[] lines) =>
                Math.Max(name.Length * 1.35, lines.Length == 0 ? 0 : lines.Max(l => l.Length) * 1.0) + 2;

            // The double teal line under the letterhead.
            Row stripe = NewRow(++r, 6);
            for (int c = 1; c <= columns; c++)
            {
                stripe.Append(StyleCell(c, r, SLine));
            }

            data.Append(stripe);

            // The report title.
            Row titleRow = NewRow(++r, 24);
            titleRow.Append(TextCell(1, r, report.Title, STitle));
            data.Append(titleRow);
            Merge(merges, 1, columns, r);

            // The information rows.
            foreach ((string key, string value) in report.Meta)
            {
                Row meta = NewRow(++r, 18);
                meta.Append(TextCell(1, r, key, SMetaKey));
                meta.Append(TextCell(2, r, value, SMetaValue));
                Measure(widths, 0, key);
                data.Append(meta);
                Merge(merges, 2, columns, r);
            }

            r++; // a blank row before the tables

            uint? frozen = null;
            uint filterTo = 0;
            foreach (Block block in blocks)
            {
                if (block.Title is { } title)
                {
                    Row section = NewRow(++r, 22);
                    section.Append(TextCell(1, r, title, SSection));
                    data.Append(section);
                    Merge(merges, 1, columns, r);
                }

                if (block.Header is { } header)
                {
                    Row head = NewRow(++r, 24);
                    for (int c = 0; c < columns; c++)
                    {
                        string text = c < header.Count ? Clean(header[c]) : string.Empty;
                        head.Append(TextCell(c + 1, r, text, SHeader));
                        Measure(widths, c, text);
                    }

                    data.Append(head);
                    frozen ??= r;
                }

                foreach (IReadOnlyList<string> line in block.Lines)
                {
                    bool total = IsTotal(line);
                    Row row = NewRow(++r, null);
                    for (int c = 0; c < columns; c++)
                    {
                        string text = c < line.Count ? Clean(line[c]) : string.Empty;
                        Measure(widths, c, text);
                        row.Append(Number(text) is { } n
                            ? NumberCell(c + 1, r, n, total ? STotalNumber : SNumber)
                            : TextCell(c + 1, r, text, total ? STotalText : SText));
                    }

                    data.Append(row);
                }

                if (frozen == r - block.Lines.Count && blocks.Count == 1)
                {
                    filterTo = r;
                }

                r++; // a blank row between parts
            }

            var worksheet = new Worksheet();
            worksheet.Append(new SheetProperties(new PageSetupProperties { FitToPage = true }));
            var view = new SheetView { WorkbookViewId = 0, RightToLeft = true, ShowGridLines = false, TabSelected = true };
            if (frozen is { } fr)
            {
                view.Append(new Pane
                {
                    VerticalSplit = 0,
                    HorizontalSplit = fr,
                    TopLeftCell = $"A{fr + 1}",
                    ActivePane = PaneValues.BottomLeft,
                    State = PaneStateValues.Frozen,
                });
                view.Append(new Selection { Pane = PaneValues.BottomLeft, ActiveCell = $"A{fr + 1}", SequenceOfReferences = new ListValue<StringValue> { InnerText = $"A{fr + 1}" } });
            }

            worksheet.Append(new SheetViews(view));
            worksheet.Append(new SheetFormatProperties { DefaultRowHeight = 16 });
            FitHalf(0, split - 1, Need(branding.NameAr, subArLines));
            if (split < columns)
            {
                FitHalf(split, columns - 1, Need(branding.NameLatin ?? string.Empty, subLatinLines));
            }

            var cols = new Columns();
            for (int c = 0; c < columns; c++)
            {
                double width = Math.Clamp(widths[c] + 3, 9, 60);
                cols.Append(new Column { Min = (uint)c + 1, Max = (uint)c + 1, Width = width, CustomWidth = true });
            }

            worksheet.Append(cols);
            worksheet.Append(data);
            if (frozen is { } h && filterTo > h)
            {
                worksheet.Append(new AutoFilter { Reference = $"A{h}:{Col(columns)}{filterTo}" });
            }

            if (merges.Count > 0)
            {
                worksheet.Append(new MergeCells(merges.Select(m => new MergeCell { Reference = m })) { Count = (uint)merges.Count });
            }

            bool landscape = columns > 6;
            worksheet.Append(new PageMargins { Left = 0.4, Right = 0.4, Top = 0.8, Bottom = 0.6, Header = 0.3, Footer = 0.3 });
            worksheet.Append(new PageSetup
            {
                PaperSize = 9,
                Orientation = landscape ? OrientationValues.Landscape : OrientationValues.Portrait,
                FitToWidth = 1,
                FitToHeight = 0,
            });
            worksheet.Append(new HeaderFooter
            {
                OddHeader = new OddHeader(
                    $"&L&\"Arial,Regular\"&8{Escape(string.Join("\n", branding.LatinLines))}&C\n\n\n\n\n&G&R&\"Arial,Bold\"&8{Escape(string.Join("\n", branding.ArabicLines))}"),
                OddFooter = new OddFooter($"&L&\"Arial,Regular\"&8&P / &N&R&\"Arial,Regular\"&8{Escape(ConfidentialLine)}"),
            });

            // The watermark on paper: the header's picture (VML). It is as tall as the page allows, and Excel lets it run down
            // behind the cells; the header's empty lines lower it.
            VmlDrawingPart vml = sheetPart.AddNewPart<VmlDrawingPart>();
            ImagePart printed = vml.AddImagePart(ImagePartType.Png);
            using (var mark = new MemoryStream(LogoWatermark.Png()))
            {
                printed.FeedData(mark);
            }

            using (Stream vmlStream = vml.GetStream(FileMode.Create))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(HeaderVml(vml.GetIdOfPart(printed), ImageInfo.Fit(LogoWatermark.Png(), 340, landscape ? 380 : 505)));
                vmlStream.Write(bytes);
            }

            worksheet.Append(new LegacyDrawingHeaderFooter { Id = sheetPart.GetIdOfPart(vml) });

            // The watermark on screen: the sheet's background, which Excel never prints.
            ImagePart background = sheetPart.AddImagePart(ImagePartType.Png);
            using (var faded = new MemoryStream(LogoWatermark.SheetPng()))
            {
                background.FeedData(faded);
            }

            worksheet.Append(new Picture { Id = sheetPart.GetIdOfPart(background) });
            sheetPart.Worksheet = worksheet;

            var sheets = new Sheets(new Sheet { Name = SheetName, SheetId = 1, Id = workbookPart.GetIdOfPart(sheetPart) });
            workbookPart.Workbook.Append(new BookViews(new WorkbookView()));
            workbookPart.Workbook.Append(sheets);
            if (frozen is { } p)
            {
                workbookPart.Workbook.Append(new DefinedNames(new DefinedName($"'{SheetName}'!${p}:${p}")
                {
                    Name = "_xlnm.Print_Titles",
                    LocalSheetId = 0,
                }));
            }

            doc.PackageProperties.Title = report.Title;
            doc.PackageProperties.Creator = branding.Name;
        }

        return stream.ToArray();
    }

    private sealed record Block(string? Title, IReadOnlyList<string>? Header, List<IReadOnlyList<string>> Lines);

    /// <summary>The CSV's parts: split on empty rows; a part's first row is its header (a single-cell first row followed by
    /// more rows is its title instead, and the next row the header).</summary>
    private static List<Block> Blocks(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var blocks = new List<Block>();
        var part = new List<IReadOnlyList<string>>();
        foreach (IReadOnlyList<string> row in rows.Append([]))
        {
            if (row.All(string.IsNullOrWhiteSpace))
            {
                if (part.Count > 0)
                {
                    string? title = null;
                    if (part.Count > 1 && part[0].Count(c => c.Length > 0) == 1 && part[1].Count > 1)
                    {
                        title = Clean(part[0].First(c => c.Length > 0));
                        part.RemoveAt(0);
                    }

                    IReadOnlyList<string> header = part[0];
                    part.RemoveAt(0);
                    blocks.Add(new Block(title, header, [.. part]));
                    part.Clear();
                }

                continue;
            }

            part.Add(row);
        }

        return blocks;
    }

    private static bool IsTotal(IReadOnlyList<string> line)
    {
        string? first = line.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim();
        return first is not null && TotalWords.Any(w => first.StartsWith(w, StringComparison.Ordinal));
    }

    /// <summary>A real number when the text is a plain decimal (no leading zero, at most 12 integer digits - a code such as
    /// «000123» or a 14-digit national id stays text).</summary>
    private static decimal? Number(string text) =>
        NumberPattern().IsMatch(text) && text.Replace("-", "", StringComparison.Ordinal).Split('.')[0].Length <= 12
        && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal n)
            ? n
            : null;

    [GeneratedRegex(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?$")]
    private static partial Regex NumberPattern();

    /// <summary>Drops the CSV formula guard's apostrophe - an inline string is never a formula.</summary>
    private static string Clean(string text) =>
        text.Length > 1 && text[0] == '\'' && text[1] is '=' or '+' or '-' or '@' or '\t' or '\r' ? text[1..] : text;

    private static void Measure(double[] widths, int column, string text)
    {
        int longest = text.Split('\n').Max(l => l.Length);
        widths[column] = Math.Max(widths[column], longest * 1.1);
    }

    private static string Escape(string text) => text.Replace("&", "&&", StringComparison.Ordinal);

    private static void Merge(List<string> merges, int from, int to, uint row)
    {
        if (to > from)
        {
            merges.Add($"{Col(from)}{row}:{Col(to)}{row}");
        }
    }

    private static string Col(int index)
    {
        string name = string.Empty;
        for (; index > 0; index = (index - 1) / 26)
        {
            name = (char)('A' + (index - 1) % 26) + name;
        }

        return name;
    }

    private static Row NewRow(uint index, double? height) =>
        height is { } h ? new Row { RowIndex = index, Height = h, CustomHeight = true } : new Row { RowIndex = index };

    private static Cell StyleCell(int column, uint row, uint style) =>
        new() { CellReference = $"{Col(column)}{row}", StyleIndex = style };

    private static Cell TextCell(int column, uint row, string text, uint style) =>
        new(new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }))
        {
            CellReference = $"{Col(column)}{row}",
            DataType = CellValues.InlineString,
            StyleIndex = style,
        };

    private static Cell NumberCell(int column, uint row, decimal value, uint style) =>
        new(new CellValue(value.ToString(CultureInfo.InvariantCulture))) { CellReference = $"{Col(column)}{row}", StyleIndex = style };

    private static string Argb(string hex) => "FF" + hex.TrimStart('#');

    private static Stylesheet Styles()
    {
        Font F(double size, string hex, bool bold = false)
        {
            var font = new Font();
            if (bold)
            {
                font.Append(new Bold());
            }

            font.Append(new FontSize { Val = size }, new Color { Rgb = Argb(hex) }, new FontName { Val = "Arial" }, new FontFamilyNumbering { Val = 2 });
            return font;
        }

        Border B(
            BorderStyleValues? top = null, string? topHex = null, BorderStyleValues? bottom = null, string? bottomHex = null, string? sideHex = null)
        {
            var border = new Border();
            border.Append(sideHex is null ? new LeftBorder() : new LeftBorder(new Color { Rgb = Argb(sideHex) }) { Style = BorderStyleValues.Thin });
            border.Append(sideHex is null ? new RightBorder() : new RightBorder(new Color { Rgb = Argb(sideHex) }) { Style = BorderStyleValues.Thin });
            border.Append(top is { } t ? new TopBorder(new Color { Rgb = Argb(topHex!) }) { Style = t } : new TopBorder());
            border.Append(bottom is { } b ? new BottomBorder(new Color { Rgb = Argb(bottomHex!) }) { Style = b } : new BottomBorder());
            border.Append(new DiagonalBorder());
            return border;
        }

        CellFormat X(uint font, uint fill, uint border, uint numFmt = 0, HorizontalAlignmentValues? h = null, bool wrap = false, uint order = 2)
        {
            var format = new CellFormat
            {
                FontId = font,
                FillId = fill,
                BorderId = border,
                NumberFormatId = numFmt,
                FormatId = 0,
                ApplyFont = true,
                ApplyFill = fill > 0,
                ApplyBorder = border > 0,
                ApplyNumberFormat = numFmt > 0,
                ApplyAlignment = true,
            };
            format.Append(new Alignment { Vertical = VerticalAlignmentValues.Center, Horizontal = h, WrapText = wrap, ReadingOrder = order });
            return format;
        }

        BorderStyleValues thin = BorderStyleValues.Thin;
        BorderStyleValues twice = BorderStyleValues.Double;
        return new Stylesheet(
            new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "#,##0.###;-#,##0.###;0" }) { Count = 1 },
            new Fonts(
                F(10, PdfTheme.Ink), F(14, PdfTheme.Navy, bold: true), F(12, PdfTheme.Navy, bold: true), F(10, PdfTheme.Muted),
                F(10, PdfTheme.Navy, bold: true), F(10, PdfTheme.Navy, bold: true), F(11, PdfTheme.Navy, bold: true),
                F(9, PdfTheme.Muted), F(15, PdfTheme.Navy, bold: true))
            { Count = 9 },
            new Fills(
                new Fill(new PatternFill { PatternType = PatternValues.None }),
                new Fill(new PatternFill { PatternType = PatternValues.Gray125 }))
            { Count = 2 },
            new Borders(
                B(), B(thin, PdfTheme.Navy, twice, PdfTheme.Navy, PdfTheme.Rule),
                B(thin, PdfTheme.Rule, thin, PdfTheme.Rule, PdfTheme.Rule), B(twice, PdfTheme.Navy, thin, PdfTheme.Navy, PdfTheme.Rule),
                B(bottom: twice, bottomHex: PdfTheme.Teal))
            { Count = 5 },
            new CellStyleFormats(new CellFormat { FontId = 0, FillId = 0, BorderId = 0, NumberFormatId = 0 }) { Count = 1 },
            new CellFormats(
                X(0, 0, 0),
                X(1, 0, 0, h: HorizontalAlignmentValues.Right),
                X(2, 0, 0, h: HorizontalAlignmentValues.Left),
                X(0, 0, 4),
                X(0, 0, 0),
                X(3, 0, 0, h: HorizontalAlignmentValues.Right),
                X(4, 0, 0, h: HorizontalAlignmentValues.Right),
                X(5, 0, 1, h: HorizontalAlignmentValues.Right, wrap: true),
                X(0, 0, 2, h: HorizontalAlignmentValues.Right),
                X(0, 0, 2, 164),
                X(4, 0, 3, h: HorizontalAlignmentValues.Right),
                X(4, 0, 3, 164),
                X(6, 0, 0, h: HorizontalAlignmentValues.Right),
                X(1, 0, 0, h: HorizontalAlignmentValues.Left, order: 1),
                X(7, 0, 0, h: HorizontalAlignmentValues.Right, wrap: true),
                X(7, 0, 0, h: HorizontalAlignmentValues.Left, wrap: true, order: 1),
                X(8, 0, 0, h: HorizontalAlignmentValues.Right))
            { Count = 17 },
            new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }) { Count = 1 });
    }

    private static string HeaderVml(string imageRelId, (long Width, long Height) size) =>
        "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" "
        + "xmlns:x=\"urn:schemas-microsoft-com:office:excel\">"
        + "<o:shapelayout v:ext=\"edit\"><o:idmap v:ext=\"edit\" data=\"1\"/></o:shapelayout>"
        + "<v:shapetype id=\"_x0000_t75\" coordsize=\"21600,21600\" o:spt=\"75\" o:preferrelative=\"t\" "
        + "path=\"m@4@5l@4@11@9@11@9@5xe\" filled=\"f\" stroked=\"f\"><v:stroke joinstyle=\"miter\"/>"
        + "<v:formulas><v:f eqn=\"if lineDrawn pixelLineWidth 0\"/><v:f eqn=\"sum @0 1 0\"/><v:f eqn=\"sum 0 0 @1\"/>"
        + "<v:f eqn=\"prod @2 1 2\"/><v:f eqn=\"prod @3 21600 pixelWidth\"/><v:f eqn=\"prod @3 21600 pixelHeight\"/>"
        + "<v:f eqn=\"sum @0 0 1\"/><v:f eqn=\"prod @6 1 2\"/><v:f eqn=\"prod @7 21600 pixelWidth\"/>"
        + "<v:f eqn=\"sum @8 21600 0\"/><v:f eqn=\"prod @7 21600 pixelHeight\"/><v:f eqn=\"sum @10 21600 0\"/></v:formulas>"
        + "<v:path o:extrusionok=\"f\" gradientshapeok=\"t\" o:connecttype=\"rect\"/><o:lock v:ext=\"edit\" aspectratio=\"t\"/></v:shapetype>"
        + "<v:shape id=\"CH\" o:spid=\"_x0000_s1025\" type=\"#_x0000_t75\" "
        + $"style=\"position:absolute;margin-left:0;margin-top:0;width:{size.Width}pt;height:{size.Height}pt;z-index:1\">"
        + $"<v:imagedata o:relid=\"{imageRelId}\" o:title=\"rowad\"/><o:lock v:ext=\"edit\" rotation=\"t\"/></v:shape></xml>";
}
