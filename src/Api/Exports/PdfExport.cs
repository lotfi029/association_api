using BuildingBlocks.Documents;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using QuestPDF.Drawing.Exceptions;

namespace Api.Exports;

/// <summary>association_docs#260: <c>POST /api/exports/pdf</c> draws the report a page already shows, because the browser of an iPhone
/// cannot print it. Like <c>POST /api/exports/xlsx</c> it reads no business data, so any signed-in caller may ask; the same size and
/// rate limits hold.
/// <para>A null item is skipped. A table is as wide as its widest row: a shorter one is padded, and a cell beyond the columns stands
/// under an unnamed one, so nothing is lost.</para></summary>
internal static class PdfExport
{
    private const int MaxCards = 4;

    /// <summary>More do not fit on the paper.</summary>
    private const int MaxColumns = 20;

    /// <summary>A table with more columns lies on a landscape page: the finance register's words alone are wider than a portrait one.</summary>
    private const int MaxPortraitColumns = 12;

    /// <summary>The table's room in points, and what the margins and the line of a cell take of its column.</summary>
    private const float PortraitRoom = 511;
    private const float LandscapeRoom = 758;
    private const float AroundText = 7.5f;

    /// <summary>Less has no room for a letter between its margins, and the PDF fails.</summary>
    private const float LeastColumn = 20;

    /// <summary>In widths of the text's own size. Room for a document's number, a date and an amount in millions; a longer word may be
    /// broken where the room is short, and a longer text makes its column no wider.</summary>
    private const float LongestWord = 7;
    private const float LongestLine = 17;

    public sealed record PdfRequest(
        string? Title, string? FileName, IReadOnlyList<XlsxExport.XlsxMetaItem?>? Meta, IReadOnlyList<PdfMetric?>? Metrics,
        IReadOnlyList<string?>? Notes, IReadOnlyList<PdfTable?>? Tables, IReadOnlyList<PdfSection?>? Sections);

    public sealed record PdfMetric(string? Label, string? Value, string? Detail);

    public sealed record PdfSection(string? Title, IReadOnlyList<PdfMetric?>? Metrics, IReadOnlyList<string?>? Notes, IReadOnlyList<PdfTable?>? Tables);

    public sealed record PdfTable(
        string? Title, IReadOnlyList<string?>? Columns, IReadOnlyList<IReadOnlyList<string?>?>? Rows, IReadOnlyList<string?>? Footer, string? Empty);

    public static void MapPdfExport(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/exports/pdf", async (PdfRequest? body, HttpContext context, TimeProvider clock, IOrganizationBrandingSource branding) =>
        {
            IEnumerable<PdfTable?> tables = [.. body?.Tables ?? [], .. (body?.Sections ?? []).SelectMany(s => s?.Tables ?? [])];
            if (tables.Any(t => Width(t) > MaxColumns)) // before a row is padded
            {
                return DoesNotFit();
            }

            bool landscape = tables.Any(t => Width(t) > MaxPortraitColumns);
            List<DocBlock> blocks = Blocks(body, landscape ? LandscapeRoom : PortraitRoom);
            if (body is null || blocks.Count == 0)
            {
                return Invalid("Export.NothingToPrint", "لا يوجد ما يمكن طباعته في هذا التقرير.");
            }

            List<(string Key, string Value)> meta = XlsxExport.Meta(body.Meta);
            if (meta.Count > 0)
            {
                blocks.Insert(0, new DocKeyValues(meta));
            }

            string title = XlsxExport.Trim(body.Title) ?? "تقرير";
            string fileName = XlsxExport.SafeName(XlsxExport.Trim(body.FileName) ?? title);
            var page = new PdfPageInfo(title, null, "", "تقرير", "سري — للاستخدام الداخلي",
                XlsxExport.ExportedBy(context), clock.GetUtcNow().UtcDateTime, IsReport: true, Landscape: landscape);
            OrganizationBranding letterhead = await branding.GetAsync(context.RequestAborted);
            try
            {
                byte[] pdf = PdfDocumentRenderer.Render(new DocumentModel(page, blocks), letterhead);
                context.Response.Headers.ContentDisposition = XlsxExport.Disposition(fileName + ".pdf");
                return Results.File(pdf, "application/pdf");
            }
            catch (DocumentLayoutException) // a column's heading stands on every page, so one taller than a page has no place
            {
                return DoesNotFit();
            }
        })
        .RequireAuthorization()
        .RequireRateLimiting(RateLimitPolicies.ExcelExport)
        .WithMetadata(new RequestSizeLimitAttribute(XlsxExport.MaxRequestBytes));

    private static IResult DoesNotFit() =>
        Invalid("Export.TableDoesNotFit", $"لا يتسع الورق لهذا الجدول: أعمدته أكثر من {MaxColumns}، أو عنوان أحد أعمدته أطول من الصفحة.");

    private static IResult Invalid(string code, string detail) =>
        Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: code, detail: detail);

    /// <summary>The page from top to bottom: the metrics, the tables, the sections, the notes.</summary>
    private static List<DocBlock> Blocks(PdfRequest? body, float room) =>
    [
        .. Cards(body?.Metrics),
        .. Tables(body?.Tables, room),
        .. (body?.Sections ?? []).OfType<PdfSection>().SelectMany(s => Section(s, room)),
        .. Notes(body?.Notes),
    ];

    private static List<DocBlock> Section(PdfSection section, float room)
    {
        List<DocBlock> blocks = [.. Cards(section.Metrics), .. Notes(section.Notes), .. Tables(section.Tables, room)];
        if (!string.IsNullOrWhiteSpace(section.Title))
        {
            blocks.Insert(0, new DocSection(null, section.Title));
        }

        return blocks;
    }

    /// <summary>Rows of about the same length: five cards are three and two, not four and a wide one.</summary>
    private static IEnumerable<DocBlock> Cards(IReadOnlyList<PdfMetric?>? metrics)
    {
        List<PdfMetric> cards = [.. (metrics ?? []).OfType<PdfMetric>().Where(m => !string.IsNullOrWhiteSpace(m.Label + m.Value + m.Detail))];
        int lines = Math.Max(1, (cards.Count + MaxCards - 1) / MaxCards);
        int inLine = Math.Max(1, (cards.Count + lines - 1) / lines);
        return cards.Chunk(inLine)
            .Select(row => new DocCards([.. row.Select(m => (m.Label ?? "", ArabicFormat.Text(m.Value), false))], [.. row.Select(m => m.Detail)]));
    }

    private static IEnumerable<DocBlock> Tables(IReadOnlyList<PdfTable?>? tables, float room) =>
        (tables ?? []).OfType<PdfTable>().Where(t => Width(t) > 0).Select(t => Table(t, room));

    private static DocTable Table(PdfTable table, float room)
    {
        int width = Width(table);
        string[] headers = Cells(table.Columns, width);
        List<string[]> rows = [.. (table.Rows ?? []).Where(r => r is not null).Select(r => Cells(r, width))];
        string[]? footer = table.Footer is null ? null : Cells(table.Footer, width);
        float size = PdfBlocks.TableTextSize(width, smallWhenWide: true);

        // A number or a date broken into two lines can be misread: each column has room for its longest word, and the rest of the room goes
        // to the longer texts.
        (float Word, float Line)[] needs = [.. headers.Select((header, i) => Needs([header, footer?[i] ?? "", .. rows.Select(r => r[i])]))];
        float[] wanted = [.. needs.Select(n => AroundText + n.Word * size)];
        float[] least = [.. wanted.Select(w => Math.Min(w, LeastColumn))];
        float spare = room - wanted.Sum();
        float perLine = spare / needs.Sum(n => n.Line - n.Word + 1);
        float part = (room - least.Sum()) / Math.Max(1, wanted.Sum() - least.Sum()); // the words themselves do not fit
        return new DocTable(
            [.. headers.Select((header, i) => new PdfColumn(header, spare > 0
                ? wanted[i] + (needs[i].Line - needs[i].Word + 1) * perLine
                : least[i] + (wanted[i] - least[i]) * part))],
            rows,
            footer,
            string.IsNullOrWhiteSpace(table.Empty) ? PdfBlocks.Empty : table.Empty,
            table.Title,
            SmallWhenWide: true);
    }

    /// <summary>The widths of the longest word and of the longest line; a code under a name is a line of its own.</summary>
    private static (float Word, float Line) Needs(IReadOnlyList<string> cells)
    {
        string[] lines = [.. cells.SelectMany(c => c.Split('\n')).Distinct()];
        float word = Math.Clamp(lines.SelectMany(l => l.Split(' ')).Max(Ink), 2, LongestWord);
        return (word, Math.Clamp(lines.Max(Ink), word, LongestLine));
    }

    /// <summary>About the width of a text in the fonts of the PDF, where 1 is its font size.</summary>
    private static float Ink(string text) => text.Sum(c => c switch
    {
        'I' => 0.28f,
        >= 'A' and <= 'Z' => 0.72f,
        >= '0' and <= '9' => 0.64f,
        '_' or '-' => 0.47f,
        '/' or '.' or ',' or ':' => 0.35f,
        'س' or 'ش' or 'ص' or 'ض' => 1,
        _ => 0.55f,
    });

    private static int Width(PdfTable? table) =>
        (table?.Rows ?? []).Append(table?.Columns).Append(table?.Footer).Max(cells => cells?.Count ?? 0);

    private static string[] Cells(IReadOnlyList<string?>? cells, int width) =>
        [.. Enumerable.Range(0, width).Select(i => cells?.ElementAtOrDefault(i) ?? "")];

    private static IEnumerable<DocBlock> Notes(IReadOnlyList<string?>? notes) =>
        (notes ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => new DocText(n!, DocTextStyle.Note));
}
