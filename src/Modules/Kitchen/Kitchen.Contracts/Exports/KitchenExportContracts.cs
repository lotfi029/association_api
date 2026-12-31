using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Exports;

// EXP-K (association_docs#333): the records chosen in a list of the kitchen in one file, each as its own window shows it to this caller.

public sealed record ExportProductionLinesQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportMaterialRequestsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

/// <summary>By the transfer document, as the list has it: one that serves several material requests is one paper.</summary>
public sealed record ExportKitchenTransfersQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

/// <summary>«الصادر»: returns and write-offs together. One of a kind the caller may not see answers 404.</summary>
public sealed record ExportMaterialOutQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportMealBatchesQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportMealDistributionsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportMealWasteQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;
