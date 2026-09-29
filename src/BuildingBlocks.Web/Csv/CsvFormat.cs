using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace BuildingBlocks.Web.Csv;

/// <summary>
/// The one CSV cell format and file shape (Finance F8, R12): promoted unchanged from Kitchen's
/// <c>KitchenReportEndpoints.Cell</c> (FIX-2 B5), which now delegates here - its CSV was proved byte-identical before and
/// after the move. Numbers and dates are written with the invariant culture. <b>The formula-injection guard:</b> a TEXT
/// cell starting with <c>= + - @</c>, a tab or a carriage return gets a leading apostrophe, so a spreadsheet shows it as
/// text instead of running it; numbers are left alone (a negative amount stays a number). A cell holding a comma, a quote
/// or a line break is quoted, its quotes doubled. Files are UTF-8 with a BOM, so a spreadsheet opens the Arabic correctly.
/// </summary>
public static class CsvFormat
{
    public static string Cell(object? value)
    {
        string text = value switch
        {
            null => string.Empty,
            decimal d => d.ToString(CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
        if (value is string && text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            text = "'" + text;
        }

        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    /// <summary>One CSV line (no line break) from its cells.</summary>
    public static string Row(params object?[] cells) => string.Join(',', cells.Select(Cell));

    /// <summary>The CSV as a UTF-8-with-BOM <c>text/csv</c> file download.</summary>
    public static IResult File(string csv, string fileName) =>
        Microsoft.AspNetCore.Http.Results.File(
            Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", fileName);
}
