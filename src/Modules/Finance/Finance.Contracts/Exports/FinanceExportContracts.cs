using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;

namespace Finance.Contracts.Exports;

/// <summary>EXP-F (association_docs#331): the chosen movements, loans or checks in one file, each as its own page shows it to this caller.</summary>
public sealed record ExportTransactionsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportLoansQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportReconciliationsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;
