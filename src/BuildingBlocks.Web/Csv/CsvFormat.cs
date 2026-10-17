using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace BuildingBlocks.Web.Csv;

/// <summary>
/// The one CSV cell format and file shape (Finance F8, R12): promoted unchanged from Kitchen's
/// <c>KitchenReportEndpoints.Cell</c> (FIX-2 B5), which now delegates here - its CSV was proved byte-identical before and
/// after the move. Numbers are written with the invariant culture. <b>BS-A6 (A8, was CSV-1's ISO):</b> a
/// <see cref="DateOnly"/> is <c>dd/MM/yyyy</c>; a <see cref="DateTime"/> / <see cref="DateTimeOffset"/> is an instant (UTC - an
/// unspecified kind is read as UTC, every stored stamp is) written as the organisation's local time <c>dd/MM/yyyy HH:mm</c> through
/// <see cref="OrganizationCalendar"/>, the zone the reports use; a <see cref="bool"/> is «نعم» / «لا». An enum is the
/// writer's job: each module maps its values through its own Arabic label table before the cell (Finance
/// <c>FinanceEnumLabels</c>, Kitchen <c>KitchenCsvLabels</c>). <b>The formula-injection guard:</b> a TEXT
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
            DateOnly d => Date(d),
            DateTime t => Local(t.Kind == DateTimeKind.Local ? new DateTimeOffset(t) : new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc))),
            DateTimeOffset t => Local(t),
            bool b => b ? "نعم" : "لا",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
        if (value is string && text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            text = "'" + text;
        }

        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    /// <summary>BS-A6: the one display format for a date in server-built text - CSV cells, the position report's total
    /// line, an error's detail - <c>dd/MM/yyyy</c> with Latin digits. JSON keeps ISO.</summary>
    public static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Local(DateTimeOffset instant) =>
        OrganizationCalendar.ToLocalTime(instant).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>One CSV line (no line break) from its cells.</summary>
    public static string Row(params object?[] cells) => string.Join(',', cells.Select(Cell));

    /// <summary>The CSV as a UTF-8-with-BOM <c>text/csv</c> file download.</summary>
    public static IResult File(string csv, string fileName) =>
        Microsoft.AspNetCore.Http.Results.File(
            Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", fileName);
}
