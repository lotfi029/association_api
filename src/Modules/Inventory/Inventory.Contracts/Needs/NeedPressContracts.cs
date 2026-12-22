using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Needs;

// NWF N2 (04 "Inventory (documents made from needs)"): the «تنفيذ» / «شراء» presses. Each press answers per need what was
// made and what was refused; a need the caller can't read is refused as Need.NotFound with no number (bar: never reveal it).

/// <summary>One document a press made. <see cref="DocType"/>: <c>StockIssue</c> | <c>Lending</c> | <c>PurchaseOrder</c>;
/// <see cref="Status"/>: the document's status after the press (Submitted / Active, or Draft - D24 / O2).</summary>
public sealed record NeedPressDocument(string DocType, Guid Id, string Number, string Status, IReadOnlyList<Guid> NeedIds);

/// <summary>A need the press did not act on: <see cref="Code"/> is the error code, <see cref="Detail"/> its Arabic text;
/// <see cref="Number"/> is null for a need the caller can't read; <see cref="Extensions"/> carries the error's data (e.g.
/// <c>free</c> for Need.NotAvailable).</summary>
public sealed record NeedPressRefusal(Guid NeedId, string? Number, string Code, string Detail, IReadOnlyDictionary<string, object?>? Extensions = null);

public sealed record NeedPressResult(IReadOnlyList<NeedPressDocument> Made, IReadOnlyList<NeedPressRefusal> Refused)
{
    /// <summary>A preview's answer (else null): the documents the press would make; <see cref="Made"/> is then empty.</summary>
    public IReadOnlyList<NeedPressPlan>? Planned { get; init; }

    /// <summary>A preview's answer (else null): the warehouses the caller may choose in the confirmation.</summary>
    public IReadOnlyList<NeedPressWarehouse>? Warehouses { get; init; }
}

/// <summary>One document a press would make. <see cref="Finishes"/>: it would be finished in the press, not left a Draft;
/// <see cref="RequiredFile"/>: <c>DistributionProof</c> | <c>Pledge</c> when only that file keeps the caller from finishing it.</summary>
public sealed record NeedPressPlan(
    string DocType, Guid WarehouseId, string WarehouseNameAr, bool Finishes, string? RequiredFile, IReadOnlyList<NeedPressPlanLine> Lines);

/// <summary>One need in a planned document: <see cref="Qty"/> in the stock unit (a lending: units; a purchase: the missing
/// quantity). <see cref="Before"/> / <see cref="After"/>: the free quantity in that warehouse; null for a purchase.</summary>
public sealed record NeedPressPlanLine(Guid NeedId, decimal Qty, decimal? Before, decimal? After);

public sealed record NeedPressWarehouse(Guid Id, string NameAr);

/// <summary>What one preview has planned so far: its units run one after another and save nothing, so a later unit must not
/// count stock an earlier one would take.</summary>
public sealed class NeedPressPreview
{
    public Dictionary<(Guid Item, Guid Warehouse), decimal> Taken { get; } = [];

    public HashSet<Guid> TakenUnits { get; } = [];
}

/// <summary>POST /api/inventory/stock-issues/from-needs (D23/D24): one stock issue per (family, warehouse).</summary>
public sealed record IssueFromNeedsCommand(
    IReadOnlyList<Guid> NeedIds, IReadOnlyDictionary<Guid, Guid>? Warehouses = null, bool Preview = false) : ICommand<NeedPressResult>;

/// <summary>POST /api/inventory/lendings/from-needs (D23): one lending per need, handed over in the press.</summary>
public sealed record LendFromNeedsCommand(
    IReadOnlyList<Guid> NeedIds, IReadOnlyDictionary<Guid, Guid>? Warehouses = null, bool Preview = false) : ICommand<NeedPressResult>;

/// <summary>POST /api/inventory/purchase-orders/from-needs (D8): one Draft PO per warehouse for the missing quantity.</summary>
public sealed record BuyFromNeedsCommand(
    IReadOnlyList<Guid> NeedIds, IReadOnlyDictionary<Guid, Guid>? Warehouses = null, bool Preview = false) : ICommand<NeedPressResult>;

/// <summary>The unit of work of a press, run in its own scope and transaction (a failure rolls back that unit only):
/// <see cref="Kind"/> <c>Issue</c> (one family's issues - a need split across warehouses stays in one transaction),
/// <c>Lending</c> (one need), <c>Purchase</c> (one warehouse's order). <see cref="WarehouseId"/>: the Purchase warehouse.
/// <see cref="Warehouses"/>: the confirmation's choice per need, used in place of the need's own warehouse. With
/// <see cref="Preview"/> the unit runs the same checks and plan and stops before it writes anything. Never mapped to a route.</summary>
public sealed record NeedPressUnitCommand(
    string Kind, IReadOnlyList<Guid> NeedIds, Guid? WarehouseId, IReadOnlyDictionary<Guid, Guid>? Warehouses = null, NeedPressPreview? Preview = null) : ICommand<NeedPressResult>;

/// <summary>GET /api/inventory/needs/supply: free quantity per item per warehouse and free lendable units per item (D7:
/// every warehouse that can issue to a family - active, not a kitchen store).</summary>
public sealed record GetNeedSupplyQuery(IReadOnlyList<Guid> ItemIds) : IQuery<IReadOnlyList<NeedItemSupply>>;

/// <summary>NWF N3/N5 (05 chips): a need a document was made from. A health-sensitive need read without Members.Health has
/// <see cref="Hidden"/> true, no id and no number («احتياج محجوب»).</summary>
public sealed record DocumentNeedChip(Guid? Id, string? Number, bool Hidden);
