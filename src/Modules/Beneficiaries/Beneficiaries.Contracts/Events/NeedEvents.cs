using BuildingBlocks.Events;

namespace Beneficiaries.Contracts.Events;

// NWF (04 "Integration events"): how a need's status comes back from the document's module. Declared by the consumer
// (Beneficiaries); raised by Inventory and Finance in the document's own transaction, on the outbox. Ids and primitives
// only. Never rename, move or shrink these types once shipped - the outbox stores their assembly-qualified name (K0); only a
// nullable property may be added.

/// <summary>A need-linked document was finished (stock issue submitted, expense posted): each Draft need → Completed.
/// <see cref="DocType"/> is a <c>NeedDocTypes</c> name; <see cref="On"/> the document's Cairo date.</summary>
public sealed record NeedDocumentCompleted(
    Guid EventId, DateTimeOffset OccurredAtUtc, IReadOnlyList<Guid> NeedIds, string DocType, Guid DocId, string DocNumber,
    DateOnly On) : IIntegrationEvent;

/// <summary>A finished need-linked document was undone (the issue cancelled, the expense reversed): each Completed need →
/// Reversed. A need still Draft (the Completed event not yet handled) records the document and goes straight to Reversed.</summary>
public sealed record NeedDocumentReversed(
    Guid EventId, DateTimeOffset OccurredAtUtc, IReadOnlyList<Guid> NeedIds, string DocType, Guid DocId, string DocNumber,
    string? ReversalNumber, DateOnly On, string? Reason) : IIntegrationEvent;
