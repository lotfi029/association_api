using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Documents;

/// <summary>DA-1 (association_web design v2, D-2c): one row of the unified inventory documents list — the six document
/// kinds a warehouse keeper works with, in one page. <see cref="Type"/> is <c>receipt</c>, <c>distribution</c>,
/// <c>transfer</c>, <c>adjustment</c>, <c>return</c> or <c>kitchen-issue</c>; <see cref="Status"/> is the kind's own
/// status name (the same values its own list returns). <see cref="Date"/> is the document date (a transfer's dispatch,
/// else receipt, date; a kitchen issue has none — its creation day). The counterparty is the supplier (receipt, return
/// to a supplier), the beneficiary (distribution, return from a beneficiary), the kitchen (kitchen issue) or the
/// destination warehouse (transfer); an adjustment has none. <see cref="TotalQuantity"/> sums the lines (a transfer's
/// dispatched quantities, an adjustment's counted-minus-system differences).</summary>
public sealed record InventoryDocumentRow(
    string Type,
    Guid Id,
    string Number,
    string Status,
    DateOnly Date,
    Guid WarehouseId,
    string? WarehouseNameAr,
    Guid? CounterpartyId,
    string? CounterpartyNameAr,
    int LineCount,
    decimal TotalQuantity,
    DateTime CreatedAtUtc);

/// <summary>A page of <see cref="InventoryDocumentRow"/>. <see cref="Types"/> lists the kinds the caller may read (each
/// behind its own list's View permission) — the only kinds this page can contain.</summary>
public sealed record InventoryDocumentPage(
    IReadOnlyList<InventoryDocumentRow> Items, int TotalCount, int Page, int Size, IReadOnlyList<string> Types);

/// <summary><c>GET /api/inventory/documents</c>. <paramref name="Type"/> narrows to one kind; <paramref name="Status"/> is a
/// status name (a kind without that status contributes nothing); <paramref name="Kind"/> is the warehouse kind
/// (<c>Main</c> by default, <c>Kitchen</c>, <c>All</c>) unless <paramref name="WarehouseId"/> names one; <paramref name="Search"/>
/// matches the document number; <paramref name="Page"/> is 1-based, <paramref name="Size"/> 1..200.</summary>
public sealed record GetInventoryDocumentsQuery(
    string? Type,
    string? Status,
    Guid? WarehouseId,
    string? Kind,
    DateOnly? From,
    DateOnly? To,
    string? Search,
    int Page = 1,
    int Size = 50) : IQuery<InventoryDocumentPage>;
