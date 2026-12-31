using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Exports;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Application.Features.Exports;

internal static class SelectedExportRules
{
    public static void Apply<T>(AbstractValidator<T> validator) where T : ISelectedExportQuery
    {
        validator.RuleFor(q => q.Ids).Must(ids => ids is { Count: > 0 } && ids.Distinct().Count() <= ExportLimits.MaxDocuments)
            .WithMessage($"اختر من مستند واحد إلى {ExportLimits.MaxDocuments} مستند.");
        validator.RuleFor(q => q.Format).Must(f => f is "pdf" or "xlsx").WithMessage("الصيغة: PDF أو Excel.");
    }
}

/// <summary>What one kind of document says of itself: the paper of one, and its row in the sheet.</summary>
internal sealed record ExportKind(string ManyAr, string FooterLine, IReadOnlyList<string> Columns);

/// <summary>One document of the file, made only from what its own read gave this caller (scope, prices, names, health).</summary>
internal sealed record ExportDocument(string Title, string Number, string? Stamp, IReadOnlyList<DocBlock> Blocks, IReadOnlyList<string> Row);

/// <summary>EXP-C: the file of the chosen documents, the same for every list.</summary>
internal sealed class SelectedExport(IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Reads every document through the module's own single read, so each answers for its scope and its type.</summary>
    public async Task<Result<IReadOnlyList<TDetail>>> ReadAsync<TQuery, TDetail>(
        ISelectedExportQuery query, IQueryHandler<TQuery, TDetail> one, Func<Guid, TQuery> ask, CancellationToken ct)
        where TQuery : IQuery<TDetail>
    {
        if (query.Format == "xlsx" && !user.HasPermission(InventoryPermissions.Reports.Export))
        {
            return Result.Failure<IReadOnlyList<TDetail>>(ReportErrors.ExportNotPermitted);
        }

        var details = new List<TDetail>();
        foreach (Guid id in query.Ids!.Distinct())
        {
            Result<TDetail> detail = await one.HandleAsync(ask(id), ct);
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
