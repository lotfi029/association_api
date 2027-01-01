using System.Globalization;
using System.Security.Claims;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Api.Exports;

/// <summary>
/// EXP-1 design B: the Excel export. Every report that answers <c>?format=csv</c> also answers <c>?format=xlsx</c> -
/// <see cref="UseXlsxExport"/> rewrites the query to <c>format=csv</c> before the endpoint runs, so the endpoint's own
/// permission check (<c>*.Reports.Export</c>), scope and query are exactly the CSV's; a 200 <c>text/csv</c> answer is then
/// turned into the styled sheet (<see cref="XlsxDocumentRenderer"/>) and its file name ends in <c>.xlsx</c>. Anything else
/// (an error, a non-CSV answer, a CSV over <see cref="MaxCsvBytes"/>) is passed through unchanged.
/// <para>Optional query values, read and removed before the endpoint sees the query: <c>xlsxTitle</c> (the band's title,
/// else the file name) and <c>xlsxMeta</c>, repeated, <c>label|value</c> (the filters the web shows; ≤ 20, each part ≤ 200
/// characters). «تاريخ التصدير» (Cairo time) and «صدّره» (the caller's name) are always added.</para>
/// <para><c>POST /api/exports/xlsx</c> does the same for a CSV the web builds itself (a client-side table): any signed-in
/// caller (it only reformats data the caller already holds), ≤ 5 MB, rate-limited.</para>
/// </summary>
internal static class XlsxExport
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const long MaxCsvBytes = 30L * 1024 * 1024;
    public const int MaxRequestBytes = 5 * 1024 * 1024;
    private const int MaxMeta = 20;
    private const int MaxText = 200;

    public static IApplicationBuilder UseXlsxExport(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            HttpRequest request = context.Request;
            if (!HttpMethods.IsGet(request.Method)
                || !string.Equals(request.Query["format"], "xlsx", StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            Dictionary<string, StringValues> query = QueryHelpers.ParseQuery(request.QueryString.Value);
            string? title = Trim(query.GetValueOrDefault("xlsxTitle").ToString());
            List<(string Key, string Value)> meta = ParseMeta(query.GetValueOrDefault("xlsxMeta"));
            query.Remove("xlsxTitle");
            query.Remove("xlsxMeta");
            query["format"] = "csv";
            request.QueryString = QueryString.Create(query);

            Stream original = context.Response.Body;
            using var buffer = new MemoryStream();
            context.Response.Body = buffer;
            try
            {
                await next(context);
            }
            finally
            {
                context.Response.Body = original;
            }

            HttpResponse response = context.Response;
            bool csv = response.StatusCode == StatusCodes.Status200OK
                && response.ContentType?.StartsWith("text/csv", StringComparison.OrdinalIgnoreCase) == true
                && buffer.Length <= MaxCsvBytes;
            if (!csv)
            {
                buffer.Position = 0;
                await buffer.CopyToAsync(original, context.RequestAborted);
                return;
            }

            string fileName = FileName(response.Headers.ContentDisposition.ToString()) ?? "تقرير.csv";
            byte[] xlsx = await RenderAsync(context, title ?? Path.GetFileNameWithoutExtension(fileName).Replace('-', ' '), meta,
                CsvTable.Parse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
            response.ContentType = ContentType;
            response.ContentLength = xlsx.Length;
            response.Headers.ContentDisposition = Disposition(Path.ChangeExtension(fileName, ".xlsx"));
            await original.WriteAsync(xlsx, context.RequestAborted);
        });

    /// <summary>The body of <c>POST /api/exports/xlsx</c>.</summary>
    public sealed record XlsxRequest(string? Title, string? FileName, IReadOnlyList<XlsxMetaItem?>? Meta, string? Csv);

    public sealed record XlsxMetaItem(string? Key, string? Value);

    public static void MapXlsxExport(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/exports/xlsx", async (XlsxRequest body, HttpContext context) =>
        {
            if (string.IsNullOrWhiteSpace(body.Csv))
            {
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Export.CsvRequired", detail: "لا توجد بيانات للتصدير.");
            }

            List<(string Key, string Value)> meta = Meta(body.Meta);
            string title = Trim(body.Title) ?? "تقرير";
            string fileName = SafeName(Trim(body.FileName) ?? title);
            byte[] xlsx = await RenderAsync(context, title, meta, CsvTable.Parse(body.Csv));
            context.Response.Headers.ContentDisposition = Disposition(fileName + ".xlsx");
            return Results.File(xlsx, ContentType);
        })
        .RequireAuthorization()
        .RequireRateLimiting(RateLimitPolicies.ExcelExport)
        .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));

    private static async Task<byte[]> RenderAsync(HttpContext context, string title, List<(string Key, string Value)> meta, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        TimeProvider clock = context.RequestServices.GetRequiredService<TimeProvider>();
        string at = OrganizationCalendar.ToLocalTime(clock.GetUtcNow()).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        meta.Add(("تاريخ التصدير", at));
        if (ExportedBy(context) is string by)
        {
            meta.Add(("صدّره", by));
        }

        OrganizationBranding branding = await context.RequestServices.GetRequiredService<IOrganizationBrandingSource>().GetAsync(context.RequestAborted);
        return XlsxDocumentRenderer.Render(new XlsxReport(title, meta, rows), branding);
    }

    /// <summary>The caller's name, as the file says who made it.</summary>
    public static string? ExportedBy(HttpContext context) =>
        Trim(context.User.FindFirst("name")?.Value ?? context.User.FindFirst(ClaimTypes.Name)?.Value);

    /// <summary>The filters of a request body, within the limits.</summary>
    public static List<(string Key, string Value)> Meta(IReadOnlyList<XlsxMetaItem?>? items) =>
        [.. (items ?? []).Take(MaxMeta)
            .Where(m => !string.IsNullOrWhiteSpace(m?.Key))
            .Select(m => (Trim(m!.Key)!, Trim(m.Value) ?? "—"))];

    private static List<(string Key, string Value)> ParseMeta(StringValues values) =>
        [.. values.Take(MaxMeta)
            .Select(v => (v ?? string.Empty).Split('|', 2))
            .Where(p => p.Length == 2 && !string.IsNullOrWhiteSpace(p[0]))
            .Select(p => (Trim(p[0])!, Trim(p[1]) ?? "—"))];

    public static string? Trim(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string text = value.Trim();
        return text.Length > MaxText ? text[..MaxText] : text;
    }

    private static string? FileName(string header) =>
        ContentDispositionHeaderValue.TryParse(header, out ContentDispositionHeaderValue? parsed)
            ? (parsed.FileNameStar.HasValue ? parsed.FileNameStar.Value : HeaderUtilities.RemoveQuotes(parsed.FileName).Value)
            : null;

    public static string SafeName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '"' or '\\' or '/' ? '-' : c));

    public static string Disposition(string fileName)
    {
        var value = new ContentDispositionHeaderValue("attachment");
        value.SetHttpFileName(SafeName(fileName));
        return value.ToString();
    }
}
