using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>What a page header and footer print besides the organisation: the document title («ملف الأسرة»), the
/// reference under it («رقم الأسرة BEN_…»), the export number and the footer's short codes.</summary>
public sealed record PdfPageInfo(string Title, string? Reference, string ExportNumber, string FooterCodes, string ConfidentialLine);

/// <summary>FC A4 (plan §6): the page frame - A4, margins 14 (top) / 12 (bottom) / 18 (sides) mm, right to left; the header
/// (logo ≈ 18 mm, the organisation's name in navy, the contact line, the title and reference in teal, a 2 pt navy rule) and
/// the footer («سري — للاستخدام الداخلي · BEN · EXP · صفحة X من Y»).</summary>
public static class PdfLayout
{
    public static void Page(PageDescriptor page, OrganizationBranding branding, PdfPageInfo info)
    {
        DocumentFonts.EnsureRegistered();
        page.Size(PageSizes.A4);
        page.MarginTop(14, Unit.Millimetre);
        page.MarginBottom(12, Unit.Millimetre);
        page.MarginHorizontal(18, Unit.Millimetre);
        page.ContentFromRightToLeft();
        page.DefaultTextStyle(x => x.FontFamily(DocumentFonts.Arabic, DocumentFonts.Latin).FontSize(8.5f).FontColor(PdfTheme.Ink).LineHeight(1.25f));

        page.Header().PaddingBottom(6).Column(col =>
        {
            col.Item().Row(row =>
            {
                row.ConstantItem(18, Unit.Millimetre).AlignMiddle().Image(DocumentAssets.RowadMark).FitArea();
                row.ConstantItem(3, Unit.Millimetre);
                row.RelativeItem().AlignMiddle().Column(c =>
                {
                    c.Item().Text(branding.Name).FontSize(15).Bold().FontColor(PdfTheme.Navy);
                    if (branding.ContactLine.Length > 0)
                    {
                        c.Item().Text(branding.ContactLine).FontSize(7.5f).FontColor(PdfTheme.Muted);
                    }
                });
                row.AutoItem().AlignMiddle().Column(c =>
                {
                    c.Item().AlignLeft().Text(info.Title).FontSize(15).Bold().FontColor(PdfTheme.Teal);
                    if (info.Reference is not null)
                    {
                        c.Item().AlignLeft().Text(info.Reference).FontSize(8).FontColor(PdfTheme.Muted);
                    }
                });
            });
            col.Item().PaddingTop(4).LineHorizontal(2).LineColor(PdfTheme.Navy);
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
}
