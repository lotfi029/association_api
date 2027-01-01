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

    /// <summary>The part of the table every column has, whatever it says: less has no room for a letter between its margins.</summary>
    private const float LeastShare = 0.04f;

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

            List<DocBlock> blocks = Blocks(body);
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
                XlsxExport.ExportedBy(context), clock.GetUtcNow().UtcDateTime, IsReport: true);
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
    private static List<DocBlock> Blocks(PdfRequest? body) =>
    [
        .. Cards(body?.Metrics),
        .. Tables(body?.Tables),
        .. (body?.Sections ?? []).OfType<PdfSection>().SelectMany(Section),
        .. Notes(body?.Notes),
    ];

    private static List<DocBlock> Section(PdfSection section)
    {
        List<DocBlock> blocks = [.. Cards(section.Metrics), .. Tables(section.Tables), .. Notes(section.Notes)];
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

    private static IEnumerable<DocBlock> Tables(IReadOnlyList<PdfTable?>? tables) =>
        (tables ?? []).OfType<PdfTable>().Where(t => Width(t) > 0).Select(Table);

    private static DocTable Table(PdfTable table)
    {
        int width = Width(table);
        string[] headers = Cells(table.Columns, width);
        List<string[]> rows = [.. (table.Rows ?? []).Where(r => r is not null).Select(r => Cells(r, width))];
        string[]? footer = table.Footer is null ? null : Cells(table.Footer, width);
        int[] longest = [.. headers.Select((header, i) => Math.Clamp(rows.Select(r => Longest(r[i])).Append(Longest(header)).Append(Longest(footer?[i])).Max(), 4, 30))];
        float perCharacter = (1 - LeastShare * width) / longest.Sum();
        return new DocTable(
            [.. headers.Select((header, i) => new PdfColumn(header, LeastShare + longest[i] * perCharacter))],
            rows,
            footer,
            string.IsNullOrWhiteSpace(table.Empty) ? PdfBlocks.Empty : table.Empty,
            table.Title,
            SmallWhenWide: true);
    }

    /// <summary>The characters of the longest line: a code under a name has its own.</summary>
    private static int Longest(string? cell) => (cell ?? "").Split('\n').Max(line => line.Length);

    private static int Width(PdfTable? table) =>
        (table?.Rows ?? []).Append(table?.Columns).Append(table?.Footer).Max(cells => cells?.Count ?? 0);

    private static string[] Cells(IReadOnlyList<string?>? cells, int width) =>
        [.. Enumerable.Range(0, width).Select(i => cells?.ElementAtOrDefault(i) ?? "")];

    private static IEnumerable<DocBlock> Notes(IReadOnlyList<string?>? notes) =>
        (notes ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => new DocText(n!, DocTextStyle.Note));
}
