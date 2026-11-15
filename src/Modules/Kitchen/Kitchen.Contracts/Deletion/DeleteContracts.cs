using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Deletion;

// KV2-K9 (BRD §19, ADR-KV2-2): every kitchen record can be deleted - preview, then execute with a reason, all or nothing.

public sealed record DeleteRowGroup(string Table, int Count);

public sealed record DeleteInvDoc(Guid Id, string Number, string DocType, string Status);

/// <summary>§19.3: the only reasons a delete is refused - reversing would take out of a warehouse more than it holds (the
/// materials were already used elsewhere), or a closed season without <c>Kitchen.Delete.ClosedSeason</c>.</summary>
public sealed record DeleteBlocker(string Code, string? DocumentNumber, Guid? ItemId, string? ItemNameAr, decimal? Needed, decimal? Available, string? LineNumber);

/// <summary>§19.1 step 1: the record, its cascade (rows per table), the V3 documents to cancel, what is recalculated, blockers.
/// <see cref="Token"/> is passed back to the delete: if the plan changed since, 409 <c>Delete.PlanChanged</c>.</summary>
public sealed record DeletePreview(
    string Entity, Guid Id, string? Number, string Token, bool Cascades, bool WithEffects, bool ClosedSeason, int RowCount,
    IReadOnlyList<DeleteRowGroup> Rows, IReadOnlyList<DeleteInvDoc> InvDocs, int ServingsRestored, IReadOnlyList<string> Recalculated,
    IReadOnlyList<DeleteBlocker> Blockers, IReadOnlyList<string> Notes);

public sealed record GetDeletePreviewQuery(string Entity, Guid Id) : IQuery<DeletePreview>;

public sealed record DeleteKitchenRecordCommand(string Entity, Guid Id, string Reason, bool Cascade, string? Token) : ICommand<DeletionResult>;

public sealed record DeleteRequest(string Reason, bool Cascade = false, string? Token = null);

public sealed record DeletionResult(Guid LogId, string Entity, string? Number, int RowCount, IReadOnlyList<string> CancelledDocuments);

public sealed record DeletionLogItem(
    Guid Id, Guid KitchenId, Guid? SeasonId, string Entity, Guid EntityId, string? Number, string Reason, string? CancelledInvDocs, int RowCount,
    Guid? EmployeeId, DateTime AtUtc);

public sealed record GetDeletionLogQuery(Guid? KitchenId, string? Entity, Guid? EntityId) : IQuery<IReadOnlyList<DeletionLogItem>>;

/// <summary>One log entry with its JSON snapshot of every deleted row.</summary>
public sealed record GetDeletionLogEntryQuery(Guid Id) : IQuery<DeletionLogEntry>;

public sealed record DeletionLogEntry(DeletionLogItem Item, string? SnapshotJson);
