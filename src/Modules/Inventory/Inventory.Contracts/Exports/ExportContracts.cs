using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Exports;

/// <summary>EXP-C: the chosen documents of one list, in one file. <c>pdf</c>: the document itself, each from a new page with the whole
/// letterhead; one that is not final is stamped «مسودة» or «ملغى». <c>xlsx</c>: one sheet with a row for each, for who holds
/// <c>Inventory.Reports.Export</c>. The order is the one asked for; one the caller may not open answers as if it were not there (404),
/// and no file is made. 1 to <see cref="MaxDocuments"/> documents.</summary>
public static class ExportLimits
{
    public const int MaxDocuments = 100;
}

public interface ISelectedExportQuery
{
    IReadOnlyList<Guid>? Ids { get; }

    /// <summary><c>pdf</c> | <c>xlsx</c>.</summary>
    string? Format { get; }
}

public sealed record ExportFile(byte[] Content, string ContentType, string FileName);

public sealed record ExportDocumentsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportPurchaseOrdersQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportLendingsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;
