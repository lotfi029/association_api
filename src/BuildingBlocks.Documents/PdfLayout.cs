using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>What a page header and footer print besides the organisation: the document title («ملف الأسرة»), the
/// reference under it («رقم الأسرة BEN_…»), the export number and the footer's short codes. <see cref="ExportedBy"/> and
/// <see cref="ExportedAtUtc"/> fill the letterhead's information box (EXP-1: who exported the file, and when).</summary>
public sealed record PdfPageInfo(
    string Title, string? Reference, string ExportNumber, string FooterCodes, string ConfidentialLine,
    string? ExportedBy = null, DateTime? ExportedAtUtc = null)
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

/// <summary>EXP-1 (design A, «الخطاب الرسمي»): the page frame - A4, margins 12 (top) / 12 (bottom) / 18 (sides) mm, right
/// to left. First page: the letterhead (LH: the Arabic lines on the right, the logo in the centre, the English lines on the
/// left, a thin rule under each side; the contact line; a double navy rule), the title in teal and the information box. Later pages: one compact line (name · title). Every page: the
/// organisation's logo, centred and faded to navy at about 7 % (<see cref="LogoWatermark"/>, WM), and the footer
/// «سري — للاستخدام الداخلي · codes · صفحة X من Y».</summary>
public static class PdfLayout
{
    public static void Page(PageDescriptor page, OrganizationBranding branding, PdfPageInfo info)
    {
        DocumentFonts.EnsureRegistered();
        page.Size(PageSizes.A4);
        page.MarginTop(12, Unit.Millimetre);
        page.MarginBottom(12, Unit.Millimetre);
        page.MarginHorizontal(18, Unit.Millimetre);
        page.ContentFromRightToLeft();
        page.PageColor(PdfTheme.Paper);
        page.DefaultTextStyle(x => x.FontFamily(DocumentFonts.Arabic, DocumentFonts.Latin).FontSize(8.5f).FontColor(PdfTheme.Ink).LineHeight(1.25f));

        page.Foreground().Element(Watermark);

        page.Header().PaddingBottom(6).Column(col =>
        {
            col.Item().ShowOnce().Column(head =>
            {
                head.Item().Element(c => Letterhead(c, branding));
                if (branding.ContactLine.Length > 0)
                {
                    head.Item().PaddingTop(2).AlignCenter().Text(branding.ContactLine).FontSize(7.5f).FontColor(PdfTheme.Muted);
                }

                head.Item().PaddingTop(4).LineHorizontal(1.6f).LineColor(PdfTheme.Navy);
                head.Item().PaddingTop(1.2f).LineHorizontal(0.6f).LineColor(PdfTheme.Navy);
                head.Item().PaddingTop(5).AlignCenter().Text(info.Title).FontSize(14).Bold().FontColor(PdfTheme.Teal);
                IReadOnlyList<(string Key, string Value)> meta = info.Meta();
                if (meta.Count > 0)
                {
                    head.Item().PaddingTop(4).Border(0.5f).BorderColor(PdfTheme.Line).PaddingVertical(3).PaddingHorizontal(6).Table(t =>
                    {
                        t.ColumnsDefinition(cd =>
                        {
                            cd.RelativeColumn();
                            cd.RelativeColumn();
                        });
                        foreach ((string key, string value) in meta)
                        {
                            t.Cell().PaddingVertical(1).Text(text =>
                            {
                                text.Span(key + "  ").FontColor(PdfTheme.Muted);
                                text.Span(value).SemiBold();
                            });
                        }
                    });
                }
            });

            col.Item().SkipOnce().Column(compact =>
            {
                compact.Item().Row(row =>
                {
                    row.ConstantItem(8, Unit.Millimetre).Height(8, Unit.Millimetre).AlignMiddle().AlignCenter().Image(DocumentAssets.RowadLetterhead).FitArea();
                    row.ConstantItem(2, Unit.Millimetre);
                    row.RelativeItem().AlignMiddle().Text(branding.Name).FontSize(10).Bold().FontColor(PdfTheme.Navy);
                    row.AutoItem().AlignMiddle().Text(info.Reference is null ? info.Title : $"{info.Title} · {info.Reference}")
                        .FontSize(9).Bold().FontColor(PdfTheme.Teal);
                });
                compact.Item().PaddingTop(3).LineHorizontal(1.2f).LineColor(PdfTheme.Navy);
            });
        });

        page.Footer().Column(col =>
        {
            col.Item().LineHorizontal(0.5f).LineColor(PdfTheme.Line);
            col.Item().PaddingTop(3).Row(row =>
            {
                row.RelativeItem().Text(info.ConfidentialLine + " · " + info.FooterCodes).FontSize(7).FontColor(PdfTheme.Muted);
                row.AutoItem().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7).FontColor(PdfTheme.Muted));
                    t.Span("صفحة ");
                    t.CurrentPageNumber();
                    t.Span(" من ");
                    t.TotalPages();
                });
            });
        });
    }

    /// <summary>LH: the three-column letterhead. In a right-to-left row the first item is the right one: Arabic block,
    /// logo, English block. The side blocks share the width equally so the logo stays centred.</summary>
    private static void Letterhead(IContainer container, OrganizationBranding branding) =>
        container.Row(row =>
        {
            row.RelativeItem().AlignMiddle().Element(c => SideBlock(c, branding.ArabicLines, branding.NameAr, rtl: true));
            row.ConstantItem(30, Unit.Millimetre).Height(24, Unit.Millimetre).AlignCenter().AlignMiddle().Image(DocumentAssets.RowadLetterhead).FitArea();
            row.RelativeItem().AlignMiddle().Element(c => SideBlock(c, branding.LatinLines, branding.NameLatin, rtl: false));
        });

    private static void SideBlock(IContainer container, IReadOnlyList<string> lines, string? nameLine, bool rtl)
    {
        if (lines.Count == 0)
        {
            return;
        }

        container.Column(col =>
        {
            foreach (string text in lines)
            {
                IContainer line = col.Item().PaddingVertical(0.6f);
                line = rtl ? line.AlignRight() : line.ContentFromLeftToRight().AlignLeft();
                line.Text(text).FontSize(text == nameLine ? 11.5f : 9).Bold().FontColor(PdfTheme.Navy);
            }

            IContainer rule = col.Item().PaddingTop(2);
            (rtl ? rule.AlignRight() : rule.AlignLeft()).Width(46, Unit.Millimetre).LineHorizontal(0.6f).LineColor(PdfTheme.Teal);
        });
    }

    /// <summary>WM (owner pick A): the organisation's logo, centred on the page, large (up to 120 × 160 mm) and faded to navy
    /// at 7 % (<see cref="LogoWatermark"/>). Drawn in the foreground so table fills don't hide it; the faded PNG is
    /// transparent, so the text under it stays crisp. A logo that can't be faded leaves the page without a watermark.</summary>
    private static void Watermark(IContainer container)
    {
        if (LogoWatermark.Png(DocumentAssets.RowadLetterhead) is not { } faded)
        {
            return;
        }

        container.AlignCenter().AlignMiddle().Width(120, Unit.Millimetre).Height(160, Unit.Millimetre)
            .AlignCenter().AlignMiddle().Image(faded).FitArea();
    }
}
