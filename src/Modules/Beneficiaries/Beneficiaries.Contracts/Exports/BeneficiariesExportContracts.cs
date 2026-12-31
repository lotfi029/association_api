using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;

namespace Beneficiaries.Contracts.Exports;

// EXP-B (association_docs#332): the records chosen in a list of «الأسر والكفالات» in one file, each as its own page shows it to this caller.

/// <summary>The chosen families: the whole «ملف المستفيد» of each, or a row each. A command: every family exported takes an
/// <c>EXP-YYYY-NNNNNN</c> number and leaves an audit row, as <see cref="ExportFamilyFileCommand"/> does for one.</summary>
public sealed record ExportFamiliesCommand(IReadOnlyList<Guid>? Ids, string? Format) : ICommand<ExportFile>, ISelectedExportQuery;

public sealed record ExportNeedsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportSpnSponsorshipsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportSpnOrdersQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportSpnPaymentsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;

public sealed record ExportSpnNeedsQuery(IReadOnlyList<Guid>? Ids, string? Format) : IQuery<ExportFile>, ISelectedExportQuery;
