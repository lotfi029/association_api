using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace BuildingBlocks.Documents;

/// <summary>FC A5 (plan §6, D3): draws a <see cref="DocumentModel"/> as DOCX - one right-to-left section (<c>w:bidi</c>), A4,
/// margins 14 / 12 / 18 mm; the header with the Rowad mark, the organisation, the title and the reference; the footer
/// «سري … · صفحة PAGE من NUMPAGES»; tables with <c>w:bidiVisual</c>, a repeating header row (<c>w:tblHeader</c>), rows
/// that never split (<c>w:cantSplit</c>) and fixed widths. Font Arial (D3); text through <see cref="BidiRuns"/>.</summary>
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
            HeaderPart header = main.AddNewPart<HeaderPart>();
            header.Header = BuildHeader(header, branding, model.Page);
            FooterPart footer = main.AddNewPart<FooterPart>();
            footer.Footer = BuildFooter(model.Page);

            Body body = main.Document.Body!;
            foreach (DocBlock block in model.Blocks)
            {
                foreach (OpenXmlElement element in Draw(block, ContentWidth))
                {
                    body.Append(element);
                }
            }

            body.Append(new SectionProperties(
                new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(header) },
                new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(footer) },
                new PageSize { Width = PageWidth, Height = PageHeight },
                new PageMargin { Top = 794, Bottom = 680, Left = MarginSide, Right = MarginSide, Header = 340, Footer = 340, Gutter = 0 },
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
                hr.Append(Cell(i < headers.Count ? headers[i] : "", twips[i], bold: true, color: PdfTheme.Navy, shade: true));
            }

            table.Append(hr);
        }

        foreach (IReadOnlyList<string> row in rows)
        {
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
                    tr.Append(Cell(shaded || value.Length > 0 || shadedColumns is not null ? value : ArabicFormat.Dash, twips[i], bold: shaded || cardColors is not null, color: color, shade: shaded || cardColors is not null));
                }
            }

            table.Append(tr);
        }

        if (footer is not null)
        {
            var fr = new TableRow(new TableRowProperties(new CantSplit()));
            for (int i = 0; i < twips.Length; i++)
            {
                fr.Append(Cell(i < footer.Count ? footer[i] : "", twips[i], bold: true, shade: true));
            }

            table.Append(fr);
        }

        return table;
    }

    private static TableCell Cell(string text, int width, bool bold = false, string? color = null, bool shade = false, int span = 1)
    {
        var props = new TableCellProperties(new TableCellWidth { Width = width.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa });
        if (span > 1)
        {
            props.Append(new GridSpan { Val = span });
        }

        if (shade)
        {
            props.Append(new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = PdfTheme.Shade.TrimStart('#') });
        }

        return new TableCell(props, Para(text, bold, color, 17));
    }

    private static Header BuildHeader(HeaderPart part, OrganizationBranding branding, PdfPageInfo info)
    {
        ImagePart image = part.AddImagePart(ImagePartType.Png);
        using (var ms = new MemoryStream(DocumentAssets.RowadMark))
        {
            image.FeedData(ms);
        }

        string relId = part.GetIdOfPart(image);
        const long size = 18L * 36000; // 18 mm in EMU
        var picture = new Drawing(new DW.Inline(
            new DW.Extent { Cx = size, Cy = size },
            new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
            new DW.DocProperties { Id = 1U, Name = "rowad-mark" },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(
                new PIC.Picture(
                    new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = 0U, Name = "rowad-mark.png" }, new PIC.NonVisualPictureDrawingProperties()),
                    new PIC.BlipFill(new A.Blip { Embed = relId }, new A.Stretch(new A.FillRectangle())),
                    new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = size, Cy = size }), new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U });

        const int logo = 1100;
        const int side = 3000;
        int middle = ContentWidth - logo - side;
        var logoCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = logo.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            new Paragraph(new ParagraphProperties(new BiDi()), new Run(picture)));
        var nameCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = middle.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            Para(branding.Name, bold: true, color: PdfTheme.Navy, halfPoints: 28));
        if (branding.ContactLine.Length > 0)
        {
            nameCell.Append(Para(branding.ContactLine, color: PdfTheme.Muted, halfPoints: 14));
        }

        var titleCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = side.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            Para(info.Title, bold: true, color: PdfTheme.Teal, halfPoints: 28, align: JustificationValues.Left));
        if (info.Reference is not null)
        {
            titleCell.Append(Para(info.Reference, color: PdfTheme.Muted, halfPoints: 15, align: JustificationValues.Left));
        }

        var table = new Table(TableProps(ContentWidth, borders: false),
            new TableGrid(new GridColumn { Width = logo.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = middle.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = side.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(logoCell, nameCell, titleCell));
        var rule = new Paragraph(new ParagraphProperties(
            new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 16, Color = PdfTheme.Navy.TrimStart('#') }), new BiDi(), new SpacingBetweenLines { After = "120" }));
        return new Header(table, rule);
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
