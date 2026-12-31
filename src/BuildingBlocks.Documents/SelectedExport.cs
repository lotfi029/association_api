using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using SharedKernel;

namespace BuildingBlocks.Documents;

/// <summary>What one kind of document says of itself: the paper of one, and its row in the sheet.</summary>
public sealed record ExportKind(string ManyAr, string FooterLine, IReadOnlyList<string> Columns);

/// <summary>One document of the file, made only from what its own read gave this caller (scope, prices, names, health).</summary>
public sealed record ExportDocument(string Title, string Number, string? Stamp, IReadOnlyList<DocBlock> Blocks, IReadOnlyList<string> Row);

/// <summary>EXP-C: the file of the chosen documents, the same for every list of every module. <paramref name="sheetPermission"/> is the
/// module's <c>Reports.Export</c>, and <paramref name="notPermitted"/> what a sheet answers without it.</summary>
public sealed class SelectedExport(IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user, string sheetPermission, Error notPermitted)
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Reads every document through the module's own single read, so each answers for its scope and its type.</summary>
    public Task<Result<IReadOnlyList<TDetail>>> ReadAsync<TQuery, TDetail>(
        ISelectedExportQuery query, IQueryHandler<TQuery, TDetail> one, Func<Guid, TQuery> ask, CancellationToken ct)
        where TQuery : IQuery<TDetail> =>
        ReadAsync(query, id => one.HandleAsync(ask(id), ct));

    /// <summary>The same, where a document has no single read of its own: <paramref name="one"/> answers 404 for one the caller may not open.</summary>
    public async Task<Result<IReadOnlyList<TDetail>>> ReadAsync<TDetail>(ISelectedExportQuery query, Func<Guid, Task<Result<TDetail>>> one)
    {
        if (query.Format == "xlsx" && !user.HasPermission(sheetPermission))
        {
            return Result.Failure<IReadOnlyList<TDetail>>(notPermitted);
        }

        var details = new List<TDetail>();
        foreach (Guid id in query.Ids!.Distinct())
        {
            Result<TDetail> detail = await one(id);
            if (detail.IsFailure)
            {
                return Result.Failure<IReadOnlyList<TDetail>>(detail.Error);
            }

            details.Add(detail.Value!);
        }

        return Result.Success<IReadOnlyList<TDetail>>(details);
    }

    public async Task<ExportFile> FileAsync(string format, ExportKind kind, IReadOnlyList<ExportDocument> documents, CancellationToken ct)
    {
        OrganizationBranding letterhead = await branding.GetAsync(ct);
        DateTimeOffset now = time.GetUtcNow();
        string day = ArabicFormat.Date(OrganizationCalendar.Today(time)).Replace('/', '-');
        string name = documents.Count == 1 ? $"{documents[0].Title}-{documents[0].Number}" : $"{kind.ManyAr}-{day}";
        if (format == "xlsx")
        {
            List<(string, string)> meta =
            [
                ("عدد المستندات", ArabicFormat.Number(documents.Count)),
                ("تاريخ التصدير", OrganizationCalendar.ToLocalTime(now).ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)),
                ("صدّره", ArabicFormat.Text(user.DisplayName)),
            ];
            byte[] sheet = XlsxDocumentRenderer.Render(new XlsxReport(kind.ManyAr, meta, [kind.Columns, .. documents.Select(d => d.Row)]), letterhead);
            return new ExportFile(sheet, Xlsx, name + ".xlsx");
        }

        byte[] pdf = PdfDocumentRenderer.Render(
            [.. documents.Select(d => new DocumentModel(
                new PdfPageInfo(d.Title, d.Number, d.Number, d.Number, kind.FooterLine, user.DisplayName, now.UtcDateTime, d.Stamp), d.Blocks))],
            letterhead);
        return new ExportFile(pdf, "application/pdf", name + ".pdf");
    }

    /// <summary>The big word over a document that is not final.</summary>
    public static string? Stamp(string status) => status switch
    {
        "Draft" => "مسودة",
        "Cancelled" => "ملغى",
        _ => null,
    };

    /// <summary>The facts that have something to say.</summary>
    public static DocKeyValues Facts(params (string Key, string? Value)[] facts) =>
        new([.. facts.Where(f => !string.IsNullOrWhiteSpace(f.Value)).Select(f => (f.Key, f.Value!))]);

    public static DocColumns Signatures(params string[] who) => new([.. who.Select(w => (IReadOnlyList<DocBlock>)
        [new DocText(w, DocTextStyle.Bold), new DocText("الاسم: ........................"), new DocText("التوقيع: ........................")])]);

    /// <summary>A plain number for a cell of the sheet; empty when the caller may not see it.</summary>
    public static string Cell(decimal? value) => value?.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) ?? "";

    public static string Cell(DateOnly? date) => date is null ? "" : ArabicFormat.Date(date);

    /// <summary>«12 كجم».</summary>
    public static string Qty(decimal? value, string? unit) => value is null ? ArabicFormat.Dash : $"{ArabicFormat.Number(value)} {unit}".TrimEnd();
}
