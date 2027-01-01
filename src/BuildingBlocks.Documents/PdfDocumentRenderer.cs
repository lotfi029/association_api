using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>FC A5: draws a <see cref="DocumentModel"/> as PDF with <see cref="PdfLayout"/> and <see cref="PdfBlocks"/>.</summary>
public static class PdfDocumentRenderer
{
    public static byte[] Render(DocumentModel model, OrganizationBranding branding) => Render([model], branding);

    /// <summary>EXP-C: several documents in one file, in the order given. Each starts on a new page with the whole letterhead
    /// and counts its own pages («صفحة 1 من 2»), as if it were printed alone.</summary>
    public static byte[] Render(IReadOnlyList<DocumentModel> models, OrganizationBranding branding)
    {
        DocumentFonts.EnsureRegistered();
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
        IDocument[] documents = [.. models.Select(m => One(PdfText.Clean(m), branding))]; // FC-FIX-1 (H4)
        return documents.Length == 1 ? documents[0].GeneratePdf() : Document.Merge(documents).UseOriginalPageNumbers().GeneratePdf();
    }

    private static Document One(DocumentModel model, OrganizationBranding branding) =>
        Document.Create(doc => doc.Page(page =>
        {
            PdfLayout.Page(page, branding, model.Page);
            page.Content().Column(col =>
            {
                col.Spacing(2);
                foreach (List<DocBlock> section in Sections(model.Blocks))
                {
                    // A title alone fits anywhere, so the room is asked for with what it names: it never ends a page by itself.
                    IContainer item = section[0] is DocSection ? col.Item().EnsureSpace(120) : col.Item();
                    item.Column(part =>
                    {
                        part.Spacing(2);
                        foreach (DocBlock block in section)
                        {
                            part.Item().Element(c => Draw(c, block));
                        }
                    });
                }
            });
        }));

    /// <summary>The blocks in groups, each from a section title to the block before the next one.</summary>
    private static List<List<DocBlock>> Sections(IReadOnlyList<DocBlock> blocks)
    {
        List<List<DocBlock>> sections = [];
        foreach (DocBlock block in blocks)
        {
            if (sections.Count == 0 || block is DocSection)
            {
                sections.Add([]);
            }

            sections[^1].Add(block);
        }

        return sections;
    }

    private static void Draw(IContainer c, DocBlock block)
    {
        switch (block)
        {
            case DocSection s when s.Number is int n:
                c.SectionTitle(n, s.Title, s.Badge);
                break;
            case DocSection s:
                c.PaddingTop(10).PaddingBottom(3).BorderBottom(0.75f).BorderColor(PdfTheme.Teal)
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
            case DocTable { Title: { Length: > 0 } title } titled:
                // Less room than a section asks for, or a section title would stay behind when its first table moves on.
                c.EnsureSpace(80).Column(col =>
                {
                    col.Item().PaddingTop(5).PaddingBottom(2).Text(title).Bold().FontColor(PdfTheme.Navy);
                    col.Item().Element(x => Draw(x, titled with { Title = null }));
                });
                break;
            case DocTable t:
                c.DataTable(t.Columns, t.Rows, t.Footer, t.Empty, t.SmallWhenWide);
                break;
            case DocCards cards:
                c.PaddingTop(4).StatCards(cards.Cards, cards.Details);
                break;
            case DocText t:
                Text(c, t);
                break;
            case DocBox box:
                c.PaddingTop(6).Border(0.75f).BorderColor(PdfTheme.Rule).Padding(6).Column(col =>
                {
                    foreach (DocBlock b in box.Blocks)
                    {
                        col.Item().Element(x => Draw(x, b));
                    }
                });
                break;
            case DocColumns cols:
                // Who signs stays with where they sign: the columns go to the next page together.
                c.PreventPageBreak().PaddingTop(5).Row(row =>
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
