using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>What a page header and footer print besides the organisation: the document title («ملف الأسرة»), the
/// reference under it («رقم الأسرة BEN_…»), the export number and the footer's short codes. <see cref="ExportedBy"/> and
/// <see cref="ExportedAtUtc"/> fill the letterhead's information box (EXP-1: who exported the file, and when).
/// <see cref="Stamp"/> is a word printed large across every page of a document that is not a final one («مسودة», «ملغى»).
/// <see cref="IsReport"/>: a report has the logo behind its text only; a document has it in its heading too.
/// <see cref="Landscape"/>: the page lies on its side, for a table too wide for an upright one.</summary>
public sealed record PdfPageInfo(
    string Title, string? Reference, string ExportNumber, string FooterCodes, string ConfidentialLine,
    string? ExportedBy = null, DateTime? ExportedAtUtc = null, string? Stamp = null, bool IsReport = false, bool Landscape = false)
{
    /// <summary>The information box under the title: reference, export number, who and when - only the parts that are set.</summary>
    public IReadOnlyList<(string Key, string Value)> Meta()
    {
        var pairs = new List<(string, string)>();
        if (Reference is not null)
        {
            pairs.Add(("المرجع", Reference));
        }

        if (ExportNumber.Length > 0 && ExportNumber != Reference)
        {
            pairs.Add(("رقم التصدير", ExportNumber));
        }

        if (ExportedAtUtc is not null)
        {
            pairs.Add(("تاريخ التصدير", ArabicFormat.Instant(ExportedAtUtc)));
        }

        if (!string.IsNullOrWhiteSpace(ExportedBy))
        {
            pairs.Add(("صدّره", ExportedBy.Trim()));
        }

        return pairs;
    }
}

/// <summary>EXP-C (theme «الإطار», owner pick 2026-12-30): the page frame - A4, right to left, inside a double frame (navy
/// outside, teal inside). First page: the letterhead (LH: the Arabic lines on the right, the logo in the centre, the English
/// lines on the left; the contact line), the title in a box between two double lines, and the information box, one cell for
/// each part. Later pages: one compact line (logo · name · title). Every page: the «رواد» lettering behind the text
/// (<see cref="LogoWatermark"/>), the stamp of a document that is not final, and the footer «سري — للاستخدام الداخلي ·
/// codes · صفحة X من Y».</summary>
public static class PdfLayout
{
    private const float FrameOuter = 18;
    private const float FrameInner = 22.5f;

    /// <summary>All the room there is for a title. A wider one goes on to a second line; without a limit its row cannot be laid out.</summary>
    private const float MaxTitle = 485;
    private const float MaxCompactTitle = 360;

    public static void Page(PageDescriptor page, OrganizationBranding branding, PdfPageInfo info)
    {
        DocumentFonts.EnsureRegistered();
        page.Size(info.Landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
        page.MarginTop(38);
        page.MarginBottom(32);
        page.MarginHorizontal(42);
        page.ContentFromRightToLeft();
        page.PageColor(PdfTheme.Paper);
        page.DefaultTextStyle(x => x.FontFamily(DocumentFonts.Arabic, DocumentFonts.Latin).FontSize(9).FontColor(PdfTheme.Ink).LineHeight(1.25f));

        page.Background().Element(Ground);
        if (info.Stamp is { } stamp)
        {
            page.Foreground().AlignCenter().AlignMiddle().Border(3).BorderColor(PdfTheme.StampInk).PaddingHorizontal(26).PaddingVertical(4)
                .Text(stamp).FontSize(84).ExtraBold().FontColor(PdfTheme.StampInk);
        }

        page.Header().PaddingBottom(12).Column(col =>
        {
            col.Item().ShowOnce().Column(head =>
            {
                head.Item().Element(c => Letterhead(c, branding, info.IsReport));
                if (branding.ContactLine.Length > 0)
                {
                    head.Item().PaddingTop(3).AlignCenter().Text(branding.ContactLine).FontSize(8).FontColor(PdfTheme.Muted);
                }

                head.Item().PaddingTop(10).Element(c => TitleBox(c, info.Title));
                IReadOnlyList<(string Key, string Value)> meta = info.Meta();
                if (meta.Count > 0)
                {
                    head.Item().PaddingTop(10).Border(0.75f).BorderColor(PdfTheme.Rule).Row(row =>
                    {
                        for (int i = 0; i < meta.Count; i++)
                        {
                            IContainer cell = row.RelativeItem();
                            if (i < meta.Count - 1)
                            {
                                cell = cell.BorderLeft(0.75f).BorderColor(PdfTheme.Rule);
                            }

                            (string key, string value) = meta[i];
                            cell.PaddingVertical(4).PaddingHorizontal(8).Column(c =>
                            {
                                c.Item().Text(key).FontSize(8).FontColor(PdfTheme.Muted);
                                c.Item().Text(value).FontSize(9.5f).Bold();
                            });
                        }
                    });
                }
            });

            col.Item().SkipOnce().Column(compact =>
            {
                compact.Item().Row(row =>
                {
                    if (!info.IsReport)
                    {
                        row.ConstantItem(16).Height(24).AlignMiddle().AlignCenter().Image(DocumentAssets.RowadLettering).FitArea();
                        row.ConstantItem(6);
                    }

                    row.RelativeItem().AlignMiddle().Text(branding.Name).FontSize(10.5f).Bold().FontColor(PdfTheme.Navy);
                    row.AutoItem().MaxWidth(MaxCompactTitle).AlignMiddle().Text(info.Reference is null ? info.Title : $"{info.Title} · {info.Reference}")
                        .FontSize(9.5f).Bold().FontColor(PdfTheme.Navy);
                });
                compact.Item().PaddingTop(5).Element(DoubleLine);
            });
        });

        page.Footer().Column(col =>
        {
            col.Item().LineHorizontal(0.75f).LineColor(PdfTheme.Teal);
            col.Item().PaddingTop(4).Row(row =>
            {
                row.RelativeItem().Text(info.ConfidentialLine + " · " + info.FooterCodes).FontSize(8).FontColor(PdfTheme.Muted);
                row.AutoItem().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(8).FontColor(PdfTheme.Muted));
                    t.Span("صفحة ");
                    t.CurrentPageNumber();
                    t.Span(" من ");
                    t.TotalPages();
                });
            });
        });
    }

    /// <summary>The title in a navy box between two double teal lines.</summary>
    private static void TitleBox(IContainer container, string title) =>
        container.Row(row =>
        {
            row.RelativeItem().AlignMiddle().Element(DoubleLine);
            row.ConstantItem(13);
            row.AutoItem().MaxWidth(MaxTitle).Border(1.1f).BorderColor(PdfTheme.Navy).PaddingVertical(4).PaddingHorizontal(22).Text(title).FontSize(16).Bold().FontColor(PdfTheme.Navy);
            row.ConstantItem(13);
            row.RelativeItem().AlignMiddle().Element(DoubleLine);
        });

    private static void DoubleLine(IContainer container) =>
        container.Height(3.5f).BorderTop(0.75f).BorderBottom(0.75f).BorderColor(PdfTheme.Teal);

    /// <summary>LH: the three-column letterhead. In a right-to-left row the first item is the right one: Arabic block,
    /// logo, English block. The side blocks share the width equally so the logo stays centred.</summary>
    private static void Letterhead(IContainer container, OrganizationBranding branding, bool isReport) =>
        container.Row(row =>
        {
            row.RelativeItem().AlignMiddle().Element(c => SideBlock(c, branding.ArabicLines, branding.NameAr, rtl: true));
            if (!isReport)
            {
                row.ConstantItem(60).Height(58).AlignCenter().AlignMiddle().Image(DocumentAssets.RowadLettering).FitArea();
            }

            row.RelativeItem().AlignMiddle().Element(c => SideBlock(c, branding.LatinLines, branding.NameLatin, rtl: false));
        });

    /// <summary>One side of the letterhead: the name large, then its other lines under it.</summary>
    private static void SideBlock(IContainer container, IReadOnlyList<string> lines, string? nameLine, bool rtl) =>
        container.Column(col =>
        {
            foreach (string text in lines.OrderByDescending(l => l == nameLine))
            {
                bool name = text == nameLine;
                IContainer line = col.Item().PaddingVertical(0.8f);
                line = rtl ? line.AlignRight() : line.ContentFromLeftToRight().AlignLeft();
                TextBlockDescriptor block = line.Text(text).FontSize(name ? (rtl ? 15 : 11) : 9).FontColor(name ? PdfTheme.Navy : PdfTheme.Muted);
                if (name)
                {
                    block.Bold();
                }
            }
        });

    /// <summary>Behind the text of every page: the lettering, centred, and the double frame.</summary>
    private static void Ground(IContainer container) =>
        container.Layers(layers =>
        {
            layers.PrimaryLayer().Extend().AlignCenter().AlignMiddle().Height(505).Image(LogoWatermark.Png()).FitHeight();
            layers.Layer().Padding(FrameOuter).Border(1.5f).BorderColor(PdfTheme.Navy);
            layers.Layer().Padding(FrameInner).Border(0.75f).BorderColor(PdfTheme.Teal);
        });
}
