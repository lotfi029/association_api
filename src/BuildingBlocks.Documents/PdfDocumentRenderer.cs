using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>FC A5: draws a <see cref="DocumentModel"/> as PDF with <see cref="PdfLayout"/> and <see cref="PdfBlocks"/>.</summary>
public static class PdfDocumentRenderer
{
    public static byte[] Render(DocumentModel model, OrganizationBranding branding)
    {
        DocumentFonts.EnsureRegistered();
        model = PdfText.Clean(model); // FC-FIX-1 (H4)
        static string? C(string? v) => v is null ? null : PdfText.Clean(v);
        branding = branding with
        {
            NameAr = PdfText.Clean(branding.NameAr),
            NameLatin = C(branding.NameLatin),
            MinistryAr = C(branding.MinistryAr),
            MinistryLatin = C(branding.MinistryLatin),
            RegistrationNo = C(branding.RegistrationNo),
            RegistrationYear = C(branding.RegistrationYear),
            Address = C(branding.Address),
            Phone = C(branding.Phone),
        };
        return Document.Create(doc => doc.Page(page =>
        {
            PdfLayout.Page(page, branding, model.Page);
            page.Content().Column(col =>
            {
                col.Spacing(2);
                foreach (DocBlock block in model.Blocks)
                {
                    col.Item().Element(c => Draw(c, block));
                }
            });
        })).GeneratePdf();
    }

    private static void Draw(IContainer c, DocBlock block)
    {
        switch (block)
        {
            case DocSection s when s.Number is int n:
                c.SectionTitle(n, s.Title, s.Badge);
                break;
            case DocSection s:
                c.EnsureSpace(90).PaddingTop(10).PaddingBottom(3).BorderBottom(1).BorderColor(PdfTheme.Navy)
                    .Text("• " + s.Title).FontSize(11).Bold().FontColor(PdfTheme.Navy);
                break;
            case DocTitle t:
                c.Row(row =>
                {
                    row.AutoItem().Text(t.Text).FontSize(16).Bold().FontColor(PdfTheme.Navy);
                    foreach (DocBadge b in t.Badges)
                    {
                        row.ConstantItem(6);
                        row.AutoItem().AlignMiddle().Element(x => x.Badge(b.Text, b.Color));
                    }
                });
                break;
            case DocKeyValues kv:
                c.KeyValueGrid(kv.Pairs, kv.Columns);
                break;
            case DocTable t:
                c.DataTable(t.Columns, t.Rows, t.Footer, t.Empty);
                break;
            case DocCards cards:
                c.PaddingTop(4).StatCards(cards.Cards);
                break;
            case DocText t:
                Text(c, t);
                break;
            case DocBox box:
                c.PaddingTop(5).Border(0.5f).BorderColor(PdfTheme.Line).Padding(5).Column(col =>
                {
                    foreach (DocBlock b in box.Blocks)
                    {
                        col.Item().Element(x => Draw(x, b));
                    }
                });
                break;
            case DocColumns cols:
                c.PaddingTop(5).Row(row =>
                {
                    for (int i = 0; i < cols.Columns.Count; i++)
                    {
                        if (i > 0)
                        {
                            row.ConstantItem(12);
                        }

                        IReadOnlyList<DocBlock> blocks = cols.Columns[i];
                        row.RelativeItem().Column(col =>
                        {
                            foreach (DocBlock b in blocks)
                            {
                                col.Item().Element(x => Draw(x, b));
                            }
                        });
                    }
                });
                break;
        }
    }

    private static void Text(IContainer c, DocText t)
    {
        switch (t.Style)
        {
            case DocTextStyle.Bold:
                c.PaddingTop(3).Text(t.Text).Bold();
                break;
            case DocTextStyle.Note:
                c.Note(t.Text);
                break;
            case DocTextStyle.Small:
                c.Text(t.Text).FontSize(7.5f).FontColor(PdfTheme.Muted);
                break;
            case DocTextStyle.Center:
                c.PaddingTop(8).AlignCenter().Text(t.Text).FontSize(7.5f).FontColor(PdfTheme.Muted);
                break;
            default:
                c.PaddingTop(2).Text(t.Text);
                break;
        }
    }
}
