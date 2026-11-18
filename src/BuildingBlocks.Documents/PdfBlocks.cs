using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>One column of a <see cref="PdfBlocks.DataTable"/>: its header and relative width.</summary>
public sealed record PdfColumn(string Header, float Width);

/// <summary>FC A4: the building blocks every export page is made of - a numbered section title, a key/value grid, a data table
/// (header repeated on every page, rows never split), stat cards, a badge and a note.</summary>
public static class PdfBlocks
{
    public const string Empty = "لا توجد بيانات";

    public static void SectionTitle(this IContainer container, int number, string title, string? badge = null) =>
        container.EnsureSpace(90).PaddingTop(10).PaddingBottom(4).Row(row =>
        {
            row.ConstantItem(16).Height(16).Background(PdfTheme.Navy).AlignCenter().AlignMiddle()
                .Text(number.ToString(System.Globalization.CultureInfo.InvariantCulture)).FontSize(8).Bold().FontColor("#FFFFFF");
            row.ConstantItem(6);
            row.AutoItem().AlignMiddle().Text(title).FontSize(11.5f).Bold().FontColor(PdfTheme.Navy);
            if (badge is not null)
            {
                row.ConstantItem(6);
                row.AutoItem().AlignMiddle().Element(c => c.Badge(badge, PdfTheme.Danger));
            }
        });

    public static void Badge(this IContainer container, string text, string color) =>
        container.Border(0.6f).BorderColor(color).PaddingHorizontal(5).PaddingVertical(1).Text(text).FontSize(7.5f).FontColor(color);

    public static void Note(this IContainer container, string text) =>
        container.PaddingTop(3).Text(text).FontSize(7.5f).Italic().FontColor(PdfTheme.Muted);

    /// <summary>Key/value pairs, <paramref name="columns"/> pairs per row, the key shaded.</summary>
    public static void KeyValueGrid(this IContainer container, IReadOnlyList<(string Key, string Value)> pairs, int columns = 2) =>
        container.Border(0.5f).BorderColor(PdfTheme.Line).Table(table =>
        {
            table.ColumnsDefinition(cd =>
            {
                for (int i = 0; i < columns; i++)
                {
                    cd.RelativeColumn(1.1f);
                    cd.RelativeColumn(2);
                }
            });
            foreach ((string key, string value) in pairs)
            {
                table.Cell().Background(PdfTheme.Shade).BorderBottom(0.5f).BorderColor(PdfTheme.Line).Padding(4).Text(key).Bold().FontColor(PdfTheme.Navy);
                table.Cell().BorderBottom(0.5f).BorderColor(PdfTheme.Line).Padding(4).Text(ArabicFormat.Text(value));
            }

            int rest = pairs.Count % columns;
            for (int i = 0; rest != 0 && i < (columns - rest) * 2; i++)
            {
                table.Cell().BorderBottom(0.5f).BorderColor(PdfTheme.Line);
            }
        });

    /// <summary>A table: the header row repeats on every page; a row is never split across pages; an empty table prints
    /// «لا توجد بيانات»; an optional bold footer row.</summary>
    public static void DataTable(
        this IContainer container, IReadOnlyList<PdfColumn> columns, IEnumerable<IReadOnlyList<string>> rows,
        IReadOnlyList<string>? footer = null, string emptyText = Empty)
    {
        List<IReadOnlyList<string>> list = [.. rows];
        if (list.Count == 0 && footer is null)
        {
            container.Border(0.5f).BorderColor(PdfTheme.Line).Padding(6).AlignCenter().Text(emptyText).FontColor(PdfTheme.Muted);
            return;
        }

        container.Table(table =>
        {
            table.ColumnsDefinition(cd =>
            {
                foreach (PdfColumn c in columns)
                {
                    cd.RelativeColumn(c.Width);
                }
            });
            table.Header(h =>
            {
                foreach (PdfColumn c in columns)
                {
                    h.Cell().Background(PdfTheme.Navy).Padding(3).Text(c.Header).Bold().FontSize(8).FontColor(PdfTheme.Paper);
                }
            });
            if (list.Count == 0)
            {
                table.Cell().ColumnSpan((uint)columns.Count).Padding(6).AlignCenter().Text(emptyText).FontColor(PdfTheme.Muted);
            }

            for (int r = 0; r < list.Count; r++)
            {
                IReadOnlyList<string> row = list[r];
                string fill = r % 2 == 1 ? PdfTheme.Shade : PdfTheme.Paper; // design A: zebra rows
                for (int i = 0; i < columns.Count; i++)
                {
                    string value = i < row.Count ? row[i] : "";
                    table.Cell().Background(fill).BorderBottom(0.5f).BorderColor(PdfTheme.Line).Padding(3).ShowEntire().Text(value.Length == 0 ? ArabicFormat.Dash : value);
                }
            }

            if (footer is not null)
            {
                for (int i = 0; i < columns.Count; i++)
                {
                    table.Cell().BorderTop(1.5f).BorderColor(PdfTheme.Navy).Padding(3).Text(i < footer.Count ? footer[i] : "").Bold().FontColor(PdfTheme.Navy);
                }
            }
        });
    }

    /// <summary>Stat cards in one row: a label and a value (red when <c>Negative</c>).</summary>
    public static void StatCards(this IContainer container, IReadOnlyList<(string Label, string Value, bool Negative)> cards) =>
        container.Row(row =>
        {
            for (int i = 0; i < cards.Count; i++)
            {
                (string label, string value, bool negative) = cards[i];
                if (i > 0)
                {
                    row.ConstantItem(5);
                }

                row.RelativeItem().Border(0.5f).BorderColor(PdfTheme.Line).Background(PdfTheme.Shade).Padding(5).Column(c =>
                {
                    c.Item().Text(label).FontSize(7.5f).FontColor(PdfTheme.Muted);
                    c.Item().Text(value).FontSize(12).Bold().FontColor(negative ? PdfTheme.Danger : PdfTheme.Navy);
                });
            }
        });
}
