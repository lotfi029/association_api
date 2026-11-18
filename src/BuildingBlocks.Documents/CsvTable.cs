using System.Text;

namespace BuildingBlocks.Documents;

/// <summary>Reads a CSV file written by <c>CsvFormat</c> (UTF-8, an optional BOM, quoted cells with doubled quotes, CRLF or
/// LF) back into rows of text, so the Excel export (design B) can be built from the same CSV every report already writes.
/// An empty line is kept as an empty row - it separates the sections of a multi-part CSV.</summary>
public static class CsvTable
{
    public static IReadOnlyList<IReadOnlyList<string>> Parse(ReadOnlySpan<byte> utf8)
    {
        if (utf8.StartsWith(Encoding.UTF8.GetPreamble()))
        {
            utf8 = utf8[3..];
        }

        return Parse(Encoding.UTF8.GetString(utf8));
    }

    public static IReadOnlyList<IReadOnlyList<string>> Parse(string text)
    {
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        bool any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"' when cell.Length == 0:
                    quoted = true;
                    any = true;
                    break;
                case ',':
                    row.Add(cell.ToString());
                    cell.Clear();
                    any = true;
                    break;
                case '\r':
                    break;
                case '\n':
                    EndRow();
                    break;
                default:
                    cell.Append(c);
                    any = true;
                    break;
            }
        }

        if (any || cell.Length > 0 || row.Count > 0)
        {
            EndRow();
        }

        return rows;

        void EndRow()
        {
            if (any || row.Count > 0)
            {
                row.Add(cell.ToString());
            }

            rows.Add(row);
            row = [];
            cell.Clear();
            any = false;
        }
    }
}
