using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace BuildingBlocks.Documents;

/// <summary>FC A5 (plan §6, D3), theme «الإطار» (EXP-C): draws a <see cref="DocumentModel"/> as DOCX - one right-to-left section
/// (<c>w:bidi</c>), A4. Every page: a navy and teal double frame, the organisation's logo as a centred faded watermark
/// (<see cref="LogoWatermark"/>) and the footer «سري … · صفحة PAGE من NUMPAGES». First page (<c>w:titlePg</c>): the letterhead; the
/// body opens with the title in a navy box and the information cells. Later pages: one compact line. Tables:
/// <c>w:bidiVisual</c>, a navy outer line and thin rules with no fill, a repeating header row (<c>w:tblHeader</c>) over a double
/// line, rows that never split (<c>w:cantSplit</c>), a total row under a double line, fixed widths. Font Arial (D3); text
/// through <see cref="BidiRuns"/>.</summary>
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
            first.Header = BuildLetterhead(first, branding, model.Page.IsReport);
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
                new PageMargin { Top = 794, Bottom = 760, Left = MarginSide, Right = MarginSide, Header = 680, Footer = 560, Gutter = 0 },
                Frame(),
                new TitlePage(),
                new BiDi()));
            main.Document.Save();
        }

        return stream.ToArray();
    }

    /// <summary>EXP-C: the page's double navy frame, measured from the paper's edge. Word draws one colour a side, so the inner
    /// line is navy here (teal in the PDF).</summary>
    private static PageBorders Frame()
    {
        string navy = PdfTheme.Navy.TrimStart('#');
        return new PageBorders(
            new TopBorder { Val = BorderValues.Double, Size = 6, Space = 18, Color = navy },
            new LeftBorder { Val = BorderValues.Double, Size = 6, Space = 18, Color = navy },
            new BottomBorder { Val = BorderValues.Double, Size = 6, Space = 18, Color = navy },
            new RightBorder { Val = BorderValues.Double, Size = 6, Space = 18, Color = navy })
        { OffsetFrom = PageBorderOffsetValues.Page };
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
                    string title = s.Number is int n ? $"{n.ToString(CultureInfo.InvariantCulture)}. {s.Title}" : "• " + s.Title;
                    Paragraph p = Para(title, bold: true, color: PdfTheme.Navy, halfPoints: 24, keepNext: true,
                        align: s.Number is null ? null : JustificationValues.Center,
                        borders: s.Number is null ? new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 6, Color = PdfTheme.Teal.TrimStart('#') }) : null,
                        before: "220", after: "100");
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

                    yield return Table(columns.Select(c => c.Item1).ToList(), null, rows, null, width, keyColumns: [.. columns.Select(c => c.Item2)]);
                    yield return Spacer();
                    break;
                }

            case DocTable t:
                if (t.Title is { Length: > 0 } over)
                {
                    yield return Para(over, bold: true);
                }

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
                    [[.. cards.Cards.Select((c, i) => $"{c.Label}\n{c.Value}" + (cards.Details?.ElementAtOrDefault(i) is { Length: > 0 } d ? "\n" + d : ""))]], null, width, cardColors: [.. cards.Cards.Select(c => c.Negative)]);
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
            new TopMargin { Width = "40", Type = TableWidthUnitValues.Dxa }, new TableCellLeftMargin { Width = 60, Type = TableWidthValues.Dxa },
            new BottomMargin { Width = "40", Type = TableWidthUnitValues.Dxa }, new TableCellRightMargin { Width = 60, Type = TableWidthValues.Dxa }));
        return props;
    }

    private static Table Table(
        IReadOnlyList<float> widths, IReadOnlyList<string>? headers, IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<string>? footer,
        int width, bool[]? keyColumns = null, bool[]? cardColors = null)
    {
        float sum = widths.Sum();
        int[] twips = [.. widths.Select(w => (int)(width * w / sum))];
        // EXP-C: a data table is ruled inside a navy line, in small type so a title of one word stays whole in a narrow column; a key/value grid has only the line under each row; cards are navy boxes.
        TableProperties tableProps = TableProps(width);
        if (keyColumns is not null)
        {
            tableProps.ReplaceChild(Borders(null, PdfTheme.Rule, vertical: false), tableProps.GetFirstChild<TableBorders>()!);
        }
        else
        {
            tableProps.ReplaceChild(Borders(PdfTheme.Navy, cardColors is null ? PdfTheme.Rule : PdfTheme.Navy), tableProps.GetFirstChild<TableBorders>()!);
        }

        var table = new Table(tableProps);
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
                hr.Append(Cell(i < headers.Count ? headers[i] : "", twips[i], bold: true, color: PdfTheme.Navy, bottomRule: true, halfPoints: 16));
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
                    bool key = keyColumns is not null && keyColumns[i];
                    string? color = cardColors is not null ? (cardColors[i] ? PdfTheme.Danger : PdfTheme.Navy) : key ? PdfTheme.Muted : null;
                    tr.Append(Cell(keyColumns is not null || value.Length > 0 ? value : ArabicFormat.Dash, twips[i],
                        bold: cardColors is not null || keyColumns is not null && !key, color: color, center: cardColors is not null, halfPoints: headers is null ? 18 : 17));
                }
            }

            table.Append(tr);
        }

        if (footer is not null)
        {
            var fr = new TableRow(new TableRowProperties(new CantSplit()));
            for (int i = 0; i < twips.Length; i++)
            {
                fr.Append(Cell(i < footer.Count ? footer[i] : "", twips[i], bold: true, color: PdfTheme.Navy, topRule: true, halfPoints: 17));
            }

            table.Append(fr);
        }

        return table;
    }

    /// <summary>A cell; its properties in the schema's order (tcW, gridSpan, tcBorders).</summary>
    private static TableCell Cell(
        string text, int width, bool bold = false, string? color = null, int span = 1, bool topRule = false, bool bottomRule = false, bool center = false,
        int halfPoints = 18)
    {
        var props = new TableCellProperties(new TableCellWidth { Width = width.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa });
        if (span > 1)
        {
            props.Append(new GridSpan { Val = span });
        }

        string navy = PdfTheme.Navy.TrimStart('#');
        if (topRule)
        {
            props.Append(new TableCellBorders(new TopBorder { Val = BorderValues.Double, Size = 6, Color = navy }));
        }
        else if (bottomRule)
        {
            props.Append(new TableCellBorders(new BottomBorder { Val = BorderValues.Double, Size = 6, Color = navy }));
        }

        return new TableCell(props, Para(text, bold, color, halfPoints, align: center ? JustificationValues.Center : null));
    }

    /// <summary>A table's lines: around it (<paramref name="outer"/>, null = none, with the bottom one kept as an inner line)
    /// and inside it.</summary>
    private static TableBorders Borders(string? outer, string inner, bool vertical = true)
    {
        string i = inner.TrimStart('#');
        string? o = outer?.TrimStart('#');
        T Outer<T>(T border) where T : BorderType
        {
            border.Val = o is null ? BorderValues.Nil : BorderValues.Single;
            if (o is not null)
            {
                border.Size = 8;
                border.Color = o;
            }

            return border;
        }

        BottomBorder bottom = o is null ? new BottomBorder { Val = BorderValues.Single, Size = 6, Color = i } : Outer(new BottomBorder());
        return new TableBorders(
            Outer(new TopBorder()), Outer(new LeftBorder()), bottom, Outer(new RightBorder()),
            new InsideHorizontalBorder { Val = BorderValues.Single, Size = 6, Color = i },
            vertical ? new InsideVerticalBorder { Val = BorderValues.Single, Size = 6, Color = i } : new InsideVerticalBorder { Val = BorderValues.Nil });
    }

    /// <summary>The body's opening: the title in a navy box, centred, and the information box, one cell for each part
    /// (reference, export number, when and who - <see cref="PdfPageInfo.Meta"/>), its name over its value.</summary>
    private static IEnumerable<OpenXmlElement> TitleAndMeta(PdfPageInfo info)
    {
        int titleWidth = Math.Min(ContentWidth, 1400 + info.Title.Length * 190);
        TableProperties titleProps = TableProps(titleWidth);
        titleProps.ReplaceChild(Borders(PdfTheme.Navy, PdfTheme.Navy), titleProps.GetFirstChild<TableBorders>()!);
        titleProps.InsertAfter(new TableJustification { Val = TableRowAlignmentValues.Center }, titleProps.GetFirstChild<TableWidth>()!);
        yield return new Table(titleProps,
            new TableGrid(new GridColumn { Width = titleWidth.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(new TableCell(
                new TableCellProperties(new TableCellWidth { Width = titleWidth.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }),
                Para(info.Title, bold: true, color: PdfTheme.Navy, halfPoints: 32, align: JustificationValues.Center, before: "40", after: "40"))));
        yield return Spacer();
        if (info.Stamp is { } stamp)
        {
            yield return Para(stamp, bold: true, color: PdfTheme.Danger, halfPoints: 40, align: JustificationValues.Center);
        }

        IReadOnlyList<(string Key, string Value)> meta = info.Meta();
        if (meta.Count == 0)
        {
            yield break;
        }

        int each = ContentWidth / meta.Count;
        TableProperties props = TableProps(ContentWidth);
        props.ReplaceChild(Borders(PdfTheme.Rule, PdfTheme.Rule), props.GetFirstChild<TableBorders>()!);
        var grid = new TableGrid();
        var row = new TableRow(new TableRowProperties(new CantSplit()));
        foreach ((string key, string value) in meta)
        {
            string w = each.ToString(CultureInfo.InvariantCulture);
            grid.Append(new GridColumn { Width = w });
            row.Append(new TableCell(
                new TableCellProperties(new TableCellWidth { Width = w, Type = TableWidthUnitValues.Dxa }),
                Para(key, color: PdfTheme.Muted, halfPoints: 16, after: "0"),
                Para(value, bold: true, halfPoints: 19)));
        }

        yield return new Table(props, grid, row);
        yield return Spacer();
    }

    /// <summary>LH: the organisation's logo as an inline picture, fitted inside <paramref name="maxWidth"/> ×
    /// <paramref name="maxHeight"/> EMU with its aspect ratio kept.</summary>
    private static Drawing Mark(HeaderPart part, long maxWidth, long maxHeight, uint id)
    {
        byte[] bytes = DocumentAssets.RowadLettering;
        ImagePart image = part.AddImagePart(ImagePartType.Png);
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
                    new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = 0U, Name = "rowad-logo.png" }, new PIC.NonVisualPictureDrawingProperties()),
                    new PIC.BlipFill(new A.Blip { Embed = relId }, new A.Stretch(new A.FillRectangle())),
                    new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }), new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U });
    }

    /// <summary>The first page's letterhead (design A, LH): one borderless three-cell row - the Arabic lines on the right,
    /// the logo in the centre, the English lines on the left (the table is <c>bidiVisual</c>, so the first cell is the right
    /// one), each side with the name first and large - then the contact line.</summary>
    private static Header BuildLetterhead(HeaderPart part, OrganizationBranding branding, bool isReport)
    {
        const int logo = 1900;
        int side = (ContentWidth - logo) / 2;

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

            foreach (string text in lines.OrderByDescending(l => l == nameLine))
            {
                bool name = text == nameLine;
                int size = name ? (rtl ? 26 : 22) : 18;
                var props = new ParagraphProperties();
                if (rtl)
                {
                    props.Append(new BiDi());
                }

                props.Append(new SpacingBetweenLines { Before = "0", After = "10" });
                props.Append(new Justification { Val = rtl ? JustificationValues.Right : JustificationValues.Left });
                var p = new Paragraph(props);
                foreach (Run r in BidiRuns.Build(text, name, name ? PdfTheme.Navy : PdfTheme.Muted, size))
                {
                    p.Append(r);
                }

                yield return p;
            }
        }

        var logoPara = new Paragraph(new ParagraphProperties(new SpacingBetweenLines { Before = "0", After = "0" }, new Justification { Val = JustificationValues.Center }));
        if (!isReport)
        {
            logoPara.Append(new Run(Mark(part, 28L * 36000, 20L * 36000, 1U)));
        }

        var table = new Table(TableProps(ContentWidth, borders: false),
            new TableGrid(new GridColumn { Width = side.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = logo.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = side.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(
                Cell(side, Side(branding.ArabicLines, branding.NameAr, rtl: true)),
                Cell(logo, [logoPara]),
                Cell(side, Side(branding.LatinLines, branding.NameLatin, rtl: false))));

        var header = new Header(Watermark(part, "1"), table);
        if (branding.ContactLine.Length > 0)
        {
            header.Append(Para(branding.ContactLine, color: PdfTheme.Muted, halfPoints: 15, align: JustificationValues.Center, before: "40", after: "0"));
        }

        header.Append(new Paragraph(new ParagraphProperties(new BiDi(), new SpacingBetweenLines { Before = "0", After = "60" })));
        return header;
    }

    /// <summary>Later pages: the mark, the organisation and «title · reference» on one line, then a double teal rule.</summary>
    private static Header BuildCompactHeader(HeaderPart part, OrganizationBranding branding, PdfPageInfo info)
    {
        int logo = info.IsReport ? 60 : 700;
        const int side = 4200;
        int middle = ContentWidth - logo - side;
        var logoCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = logo.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            info.IsReport ? new Paragraph() : new Paragraph(new ParagraphProperties(new BiDi()), new Run(Mark(part, 8L * 36000, 8L * 36000, 2U))));
        var nameCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = middle.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            Para(branding.Name, bold: true, color: PdfTheme.Navy, halfPoints: 20));
        var titleCell = new TableCell(new TableCellProperties(new TableCellWidth { Width = side.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }, new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center }),
            Para(info.Reference is null ? info.Title : $"{info.Title} · {info.Reference}", bold: true, color: PdfTheme.Navy, halfPoints: 18, align: JustificationValues.Left));
        var table = new Table(TableProps(ContentWidth, borders: false),
            new TableGrid(new GridColumn { Width = logo.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = middle.ToString(CultureInfo.InvariantCulture) }, new GridColumn { Width = side.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(logoCell, nameCell, titleCell));
        var rule = new Paragraph(new ParagraphProperties(
            new ParagraphBorders(new BottomBorder { Val = BorderValues.Double, Size = 6, Color = PdfTheme.Teal.TrimStart('#') }), new BiDi(), new SpacingBetweenLines { After = "120" }));
        return new Header(Watermark(part, "2"), table, rule);
    }

    /// <summary>EXP-C: the faded lettering (<see cref="LogoWatermark"/>), centred on the page margins - Word's own
    /// picture-watermark shape (a VML picture in the header, behind the text), so it shows on every page.</summary>
    private static Paragraph Watermark(HeaderPart part, string id)
    {
        var props = new ParagraphProperties(new BiDi(), new SpacingBetweenLines { Before = "0", After = "0", Line = "20", LineRule = LineSpacingRuleValues.Exact });
        byte[] faded = LogoWatermark.Png();
        ImagePart image = part.AddImagePart(ImagePartType.Png);
        using (var ms = new MemoryStream(faded))
        {
            image.FeedData(ms);
        }

        (long w, long h) = ImageInfo.Fit(faded, 340, 505);
        string relId = part.GetIdOfPart(image);
        string xml =
            "<w:pict xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
            "<v:shapetype id=\"_x0000_t75\" coordsize=\"21600,21600\" o:spt=\"75\" o:preferrelative=\"t\" path=\"m@4@5l@4@11@9@11@9@5xe\" filled=\"f\" stroked=\"f\">" +
            "<v:stroke joinstyle=\"miter\"/><v:formulas><v:f eqn=\"if lineDrawn pixelLineWidth 0\"/><v:f eqn=\"sum @0 1 0\"/><v:f eqn=\"sum 0 0 @1\"/>" +
            "<v:f eqn=\"prod @2 1 2\"/><v:f eqn=\"prod @3 21600 pixelWidth\"/><v:f eqn=\"prod @3 21600 pixelHeight\"/><v:f eqn=\"sum @0 0 1\"/>" +
            "<v:f eqn=\"prod @6 1 2\"/><v:f eqn=\"prod @7 21600 pixelWidth\"/><v:f eqn=\"sum @8 21600 0\"/><v:f eqn=\"prod @7 21600 pixelHeight\"/>" +
            "<v:f eqn=\"sum @10 21600 0\"/></v:formulas><v:path o:extrusionok=\"f\" gradientshapeok=\"t\" o:connecttype=\"rect\"/>" +
            "<o:lock v:ext=\"edit\" aspectratio=\"t\"/></v:shapetype>" +
            $"<v:shape id=\"WordPictureWatermark{id}\" o:spid=\"_x0000_s20{id}\" type=\"#_x0000_t75\" " +
            $"style=\"position:absolute;margin-left:0;margin-top:0;width:{w}pt;height:{h}pt;z-index:-251657216;" +
            "mso-position-horizontal:center;mso-position-horizontal-relative:margin;mso-position-vertical:center;mso-position-vertical-relative:margin\" " +
            $"o:allowincell=\"f\"><v:imagedata r:id=\"{relId}\" o:title=\"\"/></v:shape></w:pict>";
        return new Paragraph(props, new Run(new Picture(xml)));
    }

    private static Footer BuildFooter(PdfPageInfo info)
    {
        Paragraph p = Para($"{info.ConfidentialLine} · {info.FooterCodes} · صفحة ", color: PdfTheme.Muted, halfPoints: 16,
            borders: new ParagraphBorders(new TopBorder { Val = BorderValues.Single, Size = 6, Color = PdfTheme.Teal.TrimStart('#') }));
        p.Append(new SimpleField(BidiRuns.Make("1", false, false, PdfTheme.Muted, 16)) { Instruction = " PAGE " });
        foreach (Run r in BidiRuns.Build(" من ", false, PdfTheme.Muted, 16))
        {
            p.Append(r);
        }

        p.Append(new SimpleField(BidiRuns.Make("1", false, false, PdfTheme.Muted, 16)) { Instruction = " NUMPAGES " });
        return new Footer(p);
    }
}
