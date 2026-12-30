using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Exports;

public sealed record ExportDocumentsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportPurchaseOrdersQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportLendingsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;
