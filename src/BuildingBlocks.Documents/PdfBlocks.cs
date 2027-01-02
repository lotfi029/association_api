using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace BuildingBlocks.Documents;

/// <summary>One column of a <see cref="PdfBlocks.DataTable"/>: its header and relative width.</summary>
public sealed record PdfColumn(string Header, float Width);

/// <summary>FC A4: the building blocks every export page is made of - a numbered section title, a key/value grid, a data table
/// (header repeated on every page, a row split only when it is taller than one), stat cards, a badge and a note.</summary>
public static class PdfBlocks
{
    public const string Empty = "لا توجد بيانات";

    public static void SectionTitle(this IContainer container, int number, string title, string? badge = null) =>
        container.PaddingTop(12).PaddingBottom(5).Row(row =>
        {
            row.RelativeItem();
            row.AutoItem().AlignMiddle().Text($"{number.ToString(System.Globalization.CultureInfo.InvariantCulture)}. {title}").FontSize(12).Bold().FontColor(PdfTheme.Navy);
            if (badge is not null)
            {
                row.ConstantItem(6);
                row.AutoItem().AlignMiddle().Element(c => c.Badge(badge, PdfTheme.Danger));
            }

            row.RelativeItem();
        });

    public static void Badge(this IContainer container, string text, string color) =>
        container.Border(0.6f).BorderColor(color).PaddingHorizontal(3).PaddingVertical(1).Text(text).FontSize(7.5f).FontColor(color);

    public static void Note(this IContainer container, string text) =>
        container.PaddingTop(3).Text(text).FontSize(7.5f).Italic().FontColor(PdfTheme.Muted);

    /// <summary>Key/value pairs, <paramref name="columns"/> pairs per row, each over a thin rule.</summary>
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
                table.Cell().BorderBottom(0.75f).BorderColor(PdfTheme.Rule).PaddingVertical(4).PaddingHorizontal(3).Text(key).FontColor(PdfTheme.Muted);
                table.Cell().BorderBottom(0.75f).BorderColor(PdfTheme.Rule).PaddingVertical(4).PaddingHorizontal(3).Text(ArabicFormat.Text(value)).SemiBold();
            }

            int rest = pairs.Count % columns;
            for (int i = 0; rest != 0 && i < (columns - rest) * 2; i++)
            {
                table.Cell().BorderBottom(0.75f).BorderColor(PdfTheme.Rule);
            }
        });

    /// <summary>The size of a table's text. The web prints 12, 10 and 9 pixels.</summary>
    public static float TableTextSize(int columns, bool smallWhenWide) => (smallWhenWide ? columns : 0) switch
    {
        >= 11 => 6.4f,
        >= 8 => 7,
        _ => 8.5f,
    };

    /// <summary>A ruled table inside a navy line, double lines under its header and over its footer: the header row repeats on
    /// every page; a row goes to the next page whole, and only one taller than a page is split; an empty table prints
    /// «لا توجد بيانات»; an optional bold footer row.</summary>
    public static void DataTable(
        this IContainer container, IReadOnlyList<PdfColumn> columns, IEnumerable<IReadOnlyList<string>> rows,
        IReadOnlyList<string>? footer = null, string emptyText = Empty, bool smallWhenWide = false)
    {
        float size = TableTextSize(columns.Count, smallWhenWide);
        List<IReadOnlyList<string>> list = [.. rows];
        if (list.Count == 0 && footer is null)
        {
            container.Border(0.75f).BorderColor(PdfTheme.Rule).Padding(6).AlignCenter().Text(emptyText).FontColor(PdfTheme.Muted);
            return;
        }

        // Right to left: the first column is the right one, so every column but the last has its line on its left.
        IContainer Column(IContainer cell, int i) =>
            i < columns.Count - 1 ? cell.BorderLeft(0.75f).BorderColor(PdfTheme.Rule) : cell;

        container.Border(1.1f).BorderColor(PdfTheme.Navy).DefaultTextStyle(x => x.FontSize(size)).Table(table =>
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
                for (int i = 0; i < columns.Count; i++)
                {
                    Column(h.Cell(), i).BorderBottom(0.75f).BorderColor(PdfTheme.Navy).PaddingBottom(2.2f)
                        .BorderBottom(0.75f).BorderColor(PdfTheme.Navy).PaddingVertical(4).PaddingHorizontal(3)
                        .Text(columns[i].Header).Bold().FontColor(PdfTheme.Navy);
                }
            });
            if (list.Count == 0)
            {
                table.Cell().ColumnSpan((uint)columns.Count).Padding(6).AlignCenter().Text(emptyText).FontColor(PdfTheme.Muted);
            }

            for (int r = 0; r < list.Count; r++)
            {
                IReadOnlyList<string> row = list[r];
                float under = r < list.Count - 1 ? 0.75f : 0;

                // One cell over all the columns: the page break is then decided for the row, never for each of its cells.
                table.Cell().ColumnSpan((uint)columns.Count).PreventPageBreak().Row(line =>
                {
                    for (int i = 0; i < columns.Count; i++)
                    {
                        string value = i < row.Count ? row[i] : "";
                        Column(line.RelativeItem(columns[i].Width), i).BorderBottom(under).BorderColor(PdfTheme.Rule).PaddingVertical(4).PaddingHorizontal(3).Text(value.Length == 0 ? ArabicFormat.Dash : value);
                    }
                });
            }

            if (footer is not null)
            {
                for (int i = 0; i < columns.Count; i++)
                {
                    Column(table.Cell(), i).BorderTop(0.75f).BorderColor(PdfTheme.Navy).PaddingTop(2.2f)
                        .BorderTop(0.75f).BorderColor(PdfTheme.Navy).PaddingVertical(4).PaddingHorizontal(3).Text(i < footer.Count ? footer[i] : "").Bold().FontColor(PdfTheme.Navy);
                }
            }
        });
    }

    /// <summary>Stat cards in one row: a label, a value (red when <c>Negative</c>) and the detail that has something to say.</summary>
    public static void StatCards(
        this IContainer container, IReadOnlyList<(string Label, string Value, bool Negative)> cards, IReadOnlyList<string?>? details = null) =>
        container.Row(row =>
        {
            for (int i = 0; i < cards.Count; i++)
            {
                (string label, string value, bool negative) = cards[i];
                if (i > 0)
                {
                    row.ConstantItem(7);
                }

                row.RelativeItem().Border(0.9f).BorderColor(PdfTheme.Navy).PaddingVertical(5).PaddingHorizontal(6).Column(c =>
                {
                    c.Item().AlignCenter().Text(label).FontSize(8).FontColor(PdfTheme.Muted);
                    c.Item().AlignCenter().Text(value).FontSize(12).Bold().FontColor(negative ? PdfTheme.Danger : PdfTheme.Navy);
                    if (details?.ElementAtOrDefault(i) is { Length: > 0 } detail)
                    {
                        c.Item().AlignCenter().Text(detail).FontSize(7.5f).FontColor(PdfTheme.Muted);
                    }
                });
            }
        });
}
