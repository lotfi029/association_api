using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace BuildingBlocks.Documents;

/// <summary>FC A5 (plan §6, D3) + EXP-1 design A: draws a <see cref="DocumentModel"/> as DOCX - one right-to-left section
/// (<c>w:bidi</c>), A4. First page (<c>w:titlePg</c>): the letterhead (the Rowad mark centred, the organisation in navy, the
/// contact line, a double navy rule); the body opens with the title in teal and the information box. Later pages: one compact
/// line. Every page: the organisation's name as a diagonal watermark (VML WordArt, navy at 7 %) and the footer
/// «سري … · صفحة PAGE من NUMPAGES». Tables: <c>w:bidiVisual</c>, a navy repeating header row (<c>w:tblHeader</c>), zebra
/// rows that never split (<c>w:cantSplit</c>), a total row under a navy rule, fixed widths. Font Arial (D3); text through
/// <see cref="BidiRuns"/>.</summary>
public static class DocxDocumentRenderer
{
    private const int PageWidth = 11906;
    private const int PageHeight = 16838;
    private const int MarginSide = 1020;
    private const int ContentWidth = PageWidth - 2 * MarginSide;

    public static byte[] Render(DocumentModel model, OrganizationBranding branding)
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            MainDocumentPart main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body());
            AddStyles(main);
            HeaderPart first = main.AddNewPart<HeaderPart>();
            first.Header = BuildLetterhead(first, branding);
            HeaderPart header = main.AddNewPart<HeaderPart>();
            header.Header = BuildCompactHeader(header, branding, model.Page);
            FooterPart footer = main.AddNewPart<FooterPart>();
            footer.Footer = BuildFooter(model.Page);
            FooterPart firstFooter = main.AddNewPart<FooterPart>();
            firstFooter.Footer = BuildFooter(model.Page);

            Body body = main.Document.Body!;
            foreach (OpenXmlElement element in TitleAndMeta(model.Page))
            {
                body.Append(element);
            }

            foreach (DocBlock block in model.Blocks)
            {
                foreach (OpenXmlElement element in Draw(block, ContentWidth))
                {
                    body.Append(element);
                }
            }

            body.Append(new SectionProperties(
                new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(header) },
                new HeaderReference { Type = HeaderFooterValues.First, Id = main.GetIdOfPart(first) },
                new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(footer) },
                new FooterReference { Type = HeaderFooterValues.First, Id = main.GetIdOfPart(firstFooter) },
                new PageSize { Width = PageWidth, Height = PageHeight },
                new PageMargin { Top = 794, Bottom = 680, Left = MarginSide, Right = MarginSide, Header = 340, Footer = 340, Gutter = 0 },
                new TitlePage(),
                new BiDi()));
            main.Document.Save();
        }

        return stream.ToArray();
    }

    private static void AddStyles(MainDocumentPart main)
    {
        StyleDefinitionsPart styles = main.AddNewPart<StyleDefinitionsPart>();
        styles.Styles = new Styles(new DocDefaults(
            new RunPropertiesDefault(new RunPropertiesBaseStyle(
                new RunFonts { Ascii = BidiRuns.Font, HighAnsi = BidiRuns.Font, ComplexScript = BidiRuns.Font, EastAsia = BidiRuns.Font },
                new FontSize { Val = "18" }, new FontSizeComplexScript { Val = "18" },
                new Languages { Val = "en-US", Bidi = "ar-EG" })),
            new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(
                new BiDi(), new SpacingBetweenLines { Before = "0", After = "40", Line = "252", LineRule = LineSpacingRuleValues.Auto }))));
    }

    /// <summary>A right-to-left paragraph; its properties in the schema's order (keepNext, pBdr, bidi, spacing, jc).</summary>
    private static Paragraph Para(
        string text, bool bold = false, string? color = null, int halfPoints = 18, JustificationValues? align = null, bool italic = false,
        bool keepNext = false, ParagraphBorders? borders = null, string? before = null, string? after = null)
    {
        var props = new ParagraphProperties();
        if (keepNext)
        {
            props.Append(new KeepNext());
        }

        if (borders is not null)
        {
            props.Append(borders);
        }

        props.Append(new BiDi());
        if (before is not null || after is not null)
        {
            props.Append(new SpacingBetweenLines { Before = before ?? "0", After = after ?? "40" });
        }

        if (align is JustificationValues a)
        {
            props.Append(new Justification { Val = a });
        }

        var p = new Paragraph(props);
        foreach (Run r in BidiRuns.Build(text, bold, color, halfPoints, italic))
        {
            p.Append(r);
        }

        return p;
    }

    private static IEnumerable<OpenXmlElement> Draw(DocBlock block, int width)
    {
        switch (block)
        {
            case DocSection s:
                {
                    string title = s.Number is int n ? $"{n.ToString(CultureInfo.InvariantCulture)}  {s.Title}" : "• " + s.Title;
                    Paragraph p = Para(title, bold: true, color: PdfTheme.Navy, halfPoints: 23, keepNext: true,
                        borders: new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 6, Color = PdfTheme.Navy.TrimStart('#') }),
                        before: "200", after: "80");
                    if (s.Badge is not null)
                    {
                        foreach (Run r in BidiRuns.Build("   " + s.Badge, false, PdfTheme.Danger, 15))
                        {
                            p.Append(r);
                        }
                    }

                    yield return p;
                    break;
                }

            case DocTitle t:
                {
                    Paragraph p = Para(t.Text, bold: true, color: PdfTheme.Navy, halfPoints: 32);
                    foreach (DocBadge b in t.Badges)
                    {
                        foreach (Run r in BidiRuns.Build($"   [{b.Text}]", false, b.Color, 16))
                        {
                            p.Append(r);
                        }
                    }

                    yield return p;
                    break;
                }

            case DocKeyValues kv:
                {
                    var columns = new List<(float, bool)>();
                    for (int i = 0; i < kv.Columns; i++)
                    {
                        columns.Add((1.1f, true));
                        columns.Add((2f, false));
                    }

                    var rows = new List<IReadOnlyList<string>>();
                    for (int i = 0; i < kv.Pairs.Count; i += kv.Columns)
                    {
                        var row = new List<string>();
                        for (int j = 0; j < kv.Columns; j++)
                        {
                            (string key, string value) = i + j < kv.Pairs.Count ? kv.Pairs[i + j] : ("", "");
                            row.Add(key);
                            row.Add(key.Length == 0 ? "" : ArabicFormat.Text(value));
                        }

                        rows.Add(row);
                    }

                    yield return Table(columns.Select(c => c.Item1).ToList(), null, rows, null, width, shadedColumns: [.. columns.Select(c => c.Item2)]);
                    yield return Spacer();
                    break;
                }

            case DocTable t:
                if (t.Rows.Count == 0 && t.Footer is null)
                {
                    yield return Para(t.Empty, color: PdfTheme.Muted, align: JustificationValues.Center);
                    break;
                }

                yield return Table([.. t.Columns.Select(c => c.Width)], [.. t.Columns.Select(c => c.Header)],
                    t.Rows.Count == 0 ? [[t.Empty]] : t.Rows, t.Footer, width);
                yield return Spacer();
                break;

            case DocCards cards:
                yield return Table([.. cards.Cards.Select(_ => 1f)], null,
                    [[.. cards.Cards.Select(c => $"{c.Label}\n{c.Value}")]], null, width, cardColors: [.. cards.Cards.Select(c => c.Negative)]);
                yield return Spacer();
                break;

            case DocText t:
                yield return t.Style switch
                {
                    DocTextStyle.Bold => Para(t.Text, bold: true),
                    DocTextStyle.Note => Para(t.Text, color: PdfTheme.Muted, halfPoints: 15, italic: true),
                    DocTextStyle.Small => Para(t.Text, color: PdfTheme.Muted, halfPoints: 15),
                    DocTextStyle.Center => Para(t.Text, color: PdfTheme.Muted, halfPoints: 15, align: JustificationValues.Center),
                    _ => Para(t.Text),
                };
                break;

            case DocBox box:
                {
                    var cell = new TableCell(new TableCellProperties(new TableCellWidth { Width = width.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }));
                    foreach (DocBlock b in box.Blocks)
                    {
                        foreach (OpenXmlElement e in Draw(b, width - 200))
                        {
                            cell.Append(e);
                        }
                    }

                    cell.Append(new Paragraph());
                    var table = new Table(TableProps(width), new TableGrid(new GridColumn { Width = width.ToString(CultureInfo.InvariantCulture) }), new TableRow(cell));
                    yield return table;
                    yield return Spacer();
                    break;
                }

            case DocColumns cols:
                {
                    int each = width / Math.Max(1, cols.Columns.Count);
                    var row = new TableRow();
                    var grid = new TableGrid();
                    foreach (IReadOnlyList<DocBlock> column in cols.Columns)
                    {
                        grid.Append(new GridColumn { Width = each.ToString(CultureInfo.InvariantCulture) });
                        var cell = new TableCell(new TableCellProperties(new TableCellWidth { Width = each.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }));
                        foreach (DocBlock b in column)
                        {
                            foreach (OpenXmlElement e in Draw(b, each - 200))
                            {
                                cell.Append(e);
                            }
                        }

                        cell.Append(new Paragraph());
                        row.Append(cell);
                    }

                    yield return new Table(TableProps(width, borders: false), grid, row);
                    yield return Spacer();
                    break;
                }
        }
    }

    private static Paragraph Spacer() => new(new ParagraphProperties(new BiDi(), new SpacingBetweenLines { Before = "0", After = "60" }));

    /// <summary>Table properties in the schema's order: bidiVisual, tblW, tblBorders, tblLayout, tblCellMar (each border list
    /// top, left, bottom, right, insideH, insideV).</summary>
    private static TableProperties TableProps(int width, bool borders = true)
    {
        var props = new TableProperties(
            new BiDiVisual(),
            new TableWidth { Width = width.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa });
        string line = PdfTheme.Line.TrimStart('#');
        props.Append(borders
            ? new TableBorders(
                new TopBorder { Val = BorderValues.Single, Size = 4, Color = line }, new LeftBorder { Val = BorderValues.Single, Size = 4, Color = line },
                new BottomBorder { Val = BorderValues.Single, Size = 4, Color = line }, new RightBorder { Val = BorderValues.Single, Size = 4, Color = line },
                new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = line }, new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = line })
            : new TableBorders(new TopBorder { Val = BorderValues.Nil }, new LeftBorder { Val = BorderValues.Nil }, new BottomBorder { Val = BorderValues.Nil },
                new RightBorder { Val = BorderValues.Nil }, new InsideHorizontalBorder { Val = BorderValues.Nil }, new InsideVerticalBorder { Val = BorderValues.Nil }));
        props.Append(new TableLayout { Type = TableLayoutValues.Fixed });
        props.Append(new TableCellMarginDefault(
            new TopMargin { Width = "40", Type = TableWidthUnitValues.Dxa }, new TableCellLeftMargin { Width = 80, Type = TableWidthValues.Dxa },
            new BottomMargin { Width = "40", Type = TableWidthUnitValues.Dxa }, new TableCellRightMargin { Width = 80, Type = TableWidthValues.Dxa }));
        return props;
    }

    private static Table Table(
        IReadOnlyList<float> widths, IReadOnlyList<string>? headers, IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<string>? footer,
        int width, bool[]? shadedColumns = null, bool[]? cardColors = null)
    {
        float sum = widths.Sum();
        int[] twips = [.. widths.Select(w => (int)(width * w / sum))];
        var table = new Table(TableProps(width));
        var grid = new TableGrid();
        foreach (int w in twips)
        {
            grid.Append(new GridColumn { Width = w.ToString(CultureInfo.InvariantCulture) });
        }

        table.Append(grid);
        if (headers is not null)
        {
            var hr = new TableRow(new TableRowProperties(new TableHeader(), new CantSplit()));
            for (int i = 0; i < twips.Length; i++)
            {
                hr.Append(Cell(i < headers.Count ? headers[i] : "", twips[i], bold: true, color: PdfTheme.Paper, fill: PdfTheme.Navy));
            }

            table.Append(hr);
        }

        bool zebra = headers is not null; // design A: zebra rows in data tables, never in key/value grids or cards
        int index = 0;
        foreach (IReadOnlyList<string> row in rows)
        {
            string? rowFill = zebra && index++ % 2 == 1 ? PdfTheme.Shade : null;
            var tr = new TableRow(new TableRowProperties(new CantSplit()));
            if (row.Count == 1 && twips.Length > 1)
            {
                tr.Append(Cell(row[0], width, span: twips.Length, color: PdfTheme.Muted));
            }
            else
            {
                for (int i = 0; i < twips.Length; i++)
                {
                    string value = i < row.Count ? row[i] : "";
                    bool shaded = shadedColumns is not null && shadedColumns[i];
                    string? color = cardColors is not null ? (cardColors[i] ? PdfTheme.Danger : PdfTheme.Navy) : shaded ? PdfTheme.Navy : null;
                    bool shade = shaded || cardColors is not null;
                    tr.Append(Cell(shaded || value.Length > 0 || shadedColumns is not null ? value : ArabicFormat.Dash, twips[i], bold: shade, color: color,
                        fill: shade ? PdfTheme.Shade : rowFill));
                }
            }

            table.Append(tr);
        }

        if (footer is not null)
        {
            var fr = new TableRow(new TableRowProperties(new CantSplit()));
            for (int i = 0; i < twips.Length; i++)
            {
                fr.Append(Cell(i < footer.Count ? footer[i] : "", twips[i], bold: true, color: PdfTheme.Navy, topRule: true));
            }

            table.Append(fr);
        }

        return table;
    }

    /// <summary>A cell; its properties in the schema's order (tcW, gridSpan, tcBorders, shd).</summary>
    private static TableCell Cell(string text, int width, bool bold = false, string? color = null, string? fill = null, int span = 1, bool topRule = false)
    {
        var props = new TableCellProperties(new TableCellWidth { Width = width.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa });
        if (span > 1)
        {
            props.Append(new GridSpan { Val = span });
        }

        if (topRule)
        {
            props.Append(new TableCellBorders(new TopBorder { Val = BorderValues.Single, Size = 12, Color = PdfTheme.Navy.TrimStart('#') }));
        }

        if (fill is not null)
        {
            props.Append(new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = fill.TrimStart('#') });
        }

        return new TableCell(props, Para(text, bold, color, 17));
    }

    /// <summary>The body's opening: the title in teal, centred, and the information box (reference, export number, when and
    /// who - <see cref="PdfPageInfo.Meta"/>).</summary>
    private static IEnumerable<OpenXmlElement> TitleAndMeta(PdfPageInfo info)
    {
        yield return Para(info.Title, bold: true, color: PdfTheme.Teal, halfPoints: 28, align: JustificationValues.Center, before: "60", after: "100");
        IReadOnlyList<(string Key, string Value)> meta = info.Meta();
        if (meta.Count == 0)
        {
            yield break;
        }

        int half = ContentWidth / 2;
        var table = new Table(TableProps(ContentWidth, borders: false),
            new TableGrid(new GridColumn { Width = half.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = half.ToString(CultureInfo.InvariantCulture) }));
        string line = PdfTheme.Line.TrimStart('#');
        table.GetFirstChild<TableProperties>()!.ReplaceChild(
            new TableBorders(
                new TopBorder { Val = BorderValues.Single, Size = 4, Color = line }, new LeftBorder { Val = BorderValues.Single, Size = 4, Color = line },
                new BottomBorder { Val = BorderValues.Single, Size = 4, Color = line }, new RightBorder { Val = BorderValues.Single, Size = 4, Color = line },
                new InsideHorizontalBorder { Val = BorderValues.Nil }, new InsideVerticalBorder { Val = BorderValues.Nil }),
            table.GetFirstChild<TableProperties>()!.GetFirstChild<TableBorders>()!);
        for (int i = 0; i < meta.Count; i += 2)
        {
            var tr = new TableRow(new TableRowProperties(new CantSplit()));
            for (int j = 0; j < 2; j++)
            {
                var props = new TableCellProperties(new TableCellWidth { Width = half.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa });
                Paragraph p = Para("", halfPoints: 17);
                if (i + j < meta.Count)
                {
                    (string key, string value) = meta[i + j];
                    p = Para(key + "  ", color: PdfTheme.Muted, halfPoints: 17);
                    foreach (Run r in BidiRuns.Build(value, true, PdfTheme.Ink, 17))
                    {
                        p.Append(r);
                    }
                }

                tr.Append(new TableCell(props, p));
            }

            table.Append(tr);
        }

        yield return table;
        yield return Spacer();
    }

    /// <summary>LH: the organisation's logo as an inline picture, fitted inside <paramref name="maxWidth"/> ×
    /// <paramref name="maxHeight"/> EMU with its aspect ratio kept (PNG or JPEG).</summary>
    private static Drawing Mark(HeaderPart part, OrganizationBranding branding, long maxWidth, long maxHeight, uint id)
    {
        byte[] bytes = branding.Logo;
        ImagePart image = part.AddImagePart(branding.LogoIsJpeg ? ImagePartType.Jpeg : ImagePartType.Png);
        using (var ms = new MemoryStream(bytes))
        {
            image.FeedData(ms);
        }

        (long cx, long cy) = ImageInfo.Fit(bytes, maxWidth, maxHeight);
        string relId = part.GetIdOfPart(image);
        return new Drawing(new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
            new DW.DocProperties { Id = id, Name = "rowad-logo" },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(
                new PIC.Picture(
                    new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = 0U, Name = branding.LogoIsJpeg ? "rowad-logo.jpg" : "rowad-logo.png" }, new PIC.NonVisualPictureDrawingProperties()),
                    new PIC.BlipFill(new A.Blip { Embed = relId }, new A.Stretch(new A.FillRectangle())),
                    new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }), new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U });
    }

    /// <summary>The first page's letterhead (design A, LH): one borderless three-cell row - the Arabic lines on the right,
    /// the logo in the centre, the English lines on the left (the table is <c>bidiVisual</c>, so the first cell is the right
    /// one), a thin teal rule under each side block - then the contact line and the double navy rule.</summary>
    private static Header BuildLetterhead(HeaderPart part, OrganizationBranding branding)
    {
        const int logo = 1900;
        int side = (ContentWidth - logo) / 2;
        string teal = PdfTheme.Teal.TrimStart('#');

        TableCell Cell(int width, IEnumerable<OpenXmlElement> content) =>
            new(new OpenXmlElement[]
            {
                new TableCellProperties(
                    new TableCellWidth { Width = width.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa },
                    new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            }.Concat(content));

        IEnumerable<OpenXmlElement> Side(IReadOnlyList<string> lines, string? nameLine, bool rtl)
        {
            if (lines.Count == 0)
            {
                yield return new Paragraph();
                yield break;
            }

            for (int i = 0; i < lines.Count; i++)
            {
                bool last = i == lines.Count - 1;
                int size = lines[i] == nameLine ? 23 : 18;
                var props = new ParagraphProperties();
                if (last)
                {
                    props.Append(new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 6, Color = teal, Space = 2 }));
                }

                if (rtl)
                {
                    props.Append(new BiDi());
                }

                props.Append(new SpacingBetweenLines { Before = "0", After = "10" });
                props.Append(new Justification { Val = rtl ? JustificationValues.Right : JustificationValues.Left });
                var p = new Paragraph(props);
                foreach (Run r in BidiRuns.Build(lines[i], true, PdfTheme.Navy, size))
                {
                    p.Append(r);
                }

                yield return p;
            }
        }

        var logoPara = new Paragraph(new ParagraphProperties(new SpacingBetweenLines { Before = "0", After = "0" }, new Justification { Val = JustificationValues.Center }),
            new Run(Mark(part, branding, 28L * 36000, 24L * 36000, 1U)));
        var table = new Table(TableProps(ContentWidth, borders: false),
            new TableGrid(new GridColumn { Width = side.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = logo.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = side.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(
                Cell(side, Side(branding.ArabicLines, branding.NameAr, rtl: true)),
                Cell(logo, [logoPara]),
                Cell(side, Side(branding.LatinLines, branding.NameLatin, rtl: false))));

        var header = new Header(Watermark(branding.Name, "1"), table);
        if (branding.ContactLine.Length > 0)
        {
            header.Append(Para(branding.ContactLine, color: PdfTheme.Muted, halfPoints: 15, align: JustificationValues.Center, before: "40", after: "0"));
        }

        header.Append(new Paragraph(new ParagraphProperties(
            new ParagraphBorders(new BottomBorder { Val = BorderValues.Double, Size = 12, Color = PdfTheme.Navy.TrimStart('#') }), new BiDi(), new SpacingBetweenLines { Before = "0", After = "120" })));
        return header;
    }

    /// <summary>Later pages: the mark, the organisation and «title · reference» on one line, then a navy rule.</summary>
    private static Header BuildCompactHeader(HeaderPart part, OrganizationBranding branding, PdfPageInfo info)
    {
        const int logo = 700;
        const int side = 4200;
        int middle = ContentWidth - logo - side;
        var logoCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = logo.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            new Paragraph(new ParagraphProperties(new BiDi()), new Run(Mark(part, branding, 8L * 36000, 8L * 36000, 2U))));
        var nameCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = middle.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            Para(branding.Name, bold: true, color: PdfTheme.Navy, halfPoints: 20));
        var titleCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = side.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            Para(info.Reference is null ? info.Title : $"{info.Title} · {info.Reference}", bold: true, color: PdfTheme.Teal, halfPoints: 18, align: JustificationValues.Left));
        var table = new Table(TableProps(ContentWidth, borders: false),
            new TableGrid(new GridColumn { Width = logo.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = middle.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = side.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(logoCell, nameCell, titleCell));
        var rule = new Paragraph(new ParagraphProperties(
            new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 12, Color = PdfTheme.Navy.TrimStart('#') }), new BiDi(), new SpacingBetweenLines { After = "120" }));
        return new Header(Watermark(branding.Name, "2"), table, rule);
    }

    /// <summary>The organisation's name across the page, turned 35° (rotation 325), navy at 7 % - Word's own watermark shape
    /// (VML WordArt in the header, centred on the margins), so it shows on every page and behind the text.</summary>
    private static Paragraph Watermark(string name, string id)
    {
        string text = System.Security.SecurityElement.Escape(name);
        string navy = PdfTheme.Navy;
        string xml =
            "<w:pict xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\">" +
            "<v:shapetype id=\"_x0000_t136\" coordsize=\"21600,21600\" o:spt=\"136\" adj=\"10800\" path=\"m@7,l@8,m@5,21600l@6,21600e\">" +
            "<v:formulas><v:f eqn=\"sum #0 0 10800\"/><v:f eqn=\"prod #0 2 1\"/><v:f eqn=\"sum 21600 0 @1\"/><v:f eqn=\"sum 0 0 @2\"/>" +
            "<v:f eqn=\"sum 21600 0 @3\"/><v:f eqn=\"if @0 @3 0\"/><v:f eqn=\"if @0 21600 @1\"/><v:f eqn=\"if @0 0 @2\"/><v:f eqn=\"if @0 @4 21600\"/>" +
            "<v:f eqn=\"mid @5 @6\"/><v:f eqn=\"mid @8 @5\"/><v:f eqn=\"mid @7 @8\"/><v:f eqn=\"mid @6 @7\"/><v:f eqn=\"sum @6 0 @5\"/></v:formulas>" +
            "<v:path textpathok=\"t\" o:connecttype=\"custom\" o:connectlocs=\"@9,0;@10,10800;@11,21600;@12,10800\" o:connectangles=\"270,180,90,0\"/>" +
            "<v:textpath on=\"t\" fitshape=\"t\"/><o:lock v:ext=\"edit\" text=\"t\" shapetype=\"t\"/></v:shapetype>" +
            $"<v:shape id=\"RowadWatermark{id}\" o:spid=\"_x0000_s20{id}\" type=\"#_x0000_t136\" " +
            "style=\"position:absolute;margin-left:0;margin-top:0;width:430pt;height:70pt;rotation:325;z-index:-251657216;" +
            "mso-position-horizontal:center;mso-position-horizontal-relative:margin;mso-position-vertical:center;mso-position-vertical-relative:margin\" " +
            $"o:allowincell=\"f\" fillcolor=\"{navy}\" stroked=\"f\"><v:fill opacity=\".07\"/>" +
            $"<v:textpath style=\"font-family:&quot;{BidiRuns.Font}&quot;;font-size:1pt;font-weight:bold\" string=\"{text}\"/></v:shape></w:pict>";
        return new Paragraph(new ParagraphProperties(new BiDi(), new SpacingBetweenLines { Before = "0", After = "0", Line = "20", LineRule = LineSpacingRuleValues.Exact }),
            new Run(new Picture(xml)));
    }

    private static Footer BuildFooter(PdfPageInfo info)
    {
        Paragraph p = Para($"{info.ConfidentialLine} · {info.FooterCodes} · صفحة ", color: PdfTheme.Muted, halfPoints: 14,
            borders: new ParagraphBorders(new TopBorder { Val = BorderValues.Single, Size = 4, Color = PdfTheme.Line.TrimStart('#') }));
        p.Append(new SimpleField(BidiRuns.Make("1", false, false, PdfTheme.Muted, 14)) { Instruction = " PAGE " });
        foreach (Run r in BidiRuns.Build(" من ", false, PdfTheme.Muted, 14))
        {
            p.Append(r);
        }

        p.Append(new SimpleField(BidiRuns.Make("1", false, false, PdfTheme.Muted, 14)) { Instruction = " NUMPAGES " });
        return new Footer(p);
    }
}
