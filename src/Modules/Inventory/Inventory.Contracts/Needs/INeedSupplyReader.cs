namespace Inventory.Contracts.Needs;

/// <summary>NWF N2: one warehouse's free stock of an item. <see cref="FreeQty"/> = actual − Draft issues (stock unit);
/// <see cref="FreeUnits"/> = lendable units Available and not damaged.</summary>
public sealed record NeedWarehouseSupply(Guid WarehouseId, string WarehouseNameAr, decimal FreeQty, int FreeUnits);

/// <summary>NWF N2 (the stock card): an item's free stock across every warehouse that can issue to a family, and the open
/// purchase orders for it.</summary>
public sealed record NeedItemSupply(
    Guid ItemId, decimal FreeQty, int FreeUnits, IReadOnlyList<NeedWarehouseSupply> Warehouses, IReadOnlyList<string> OpenOrderNumbers);

/// <summary>NWF N2: what <see cref="INeedSupplyReader.ClassifyAsync"/> is told about a Draft (or Completed lending) need.
/// <see cref="Kind"/>: <c>Issue</c> | <c>Lending</c>.</summary>
public sealed record NeedSupplyInput(Guid NeedId, string Kind, Guid ItemId, decimal Quantity);

/// <summary>NWF N2: the need's Inventory document as the window shows it (the live one, else the last).</summary>
public sealed record NeedInventoryDocument(Guid NeedId, string DocType, Guid DocId, string Number, string Status, bool IsDraft);

/// <summary>NWF N2: the live tags per need (01-product "Tags"; D6: partial stock is unavailable; D7: every warehouse).
/// Each set holds need ids; <see cref="Documents"/> the need's Inventory document, if any.</summary>
public sealed record NeedSupplyClasses(
    IReadOnlySet<Guid> Available, IReadOnlySet<Guid> Unavailable, IReadOnlySet<Guid> Buying, IReadOnlySet<Guid> AwaitingCompletion,
    IReadOnlySet<Guid> PartlyReturned, IReadOnlyDictionary<Guid, NeedInventoryDocument> Documents)
{
    /// <summary>NWF N4: the supply of every item the classified needs ask for (the board's «المتاح» column), from the same
    /// call - so a page makes one supply call, not two.</summary>
    public IReadOnlyDictionary<Guid, NeedItemSupply> Items { get; init; } = new Dictionary<Guid, NeedItemSupply>();
}

/// <summary>NWF N2 (04 "Contracts"): Inventory's read of supply for needs, batched (one call per page, never per row),
/// org-wide by design (D7). Consumed by Beneficiaries' need reads, the waiting list and (N4) the dashboard.</summary>
public interface INeedSupplyReader
{
    Task<IReadOnlyList<NeedItemSupply>> GetItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default);

    Task<NeedSupplyClasses> ClassifyAsync(IReadOnlyList<NeedSupplyInput> needs, CancellationToken ct = default);

    /// <summary>NWF N4 (the need window's «المستندات»): every Inventory document made for these needs, whatever its state -
    /// issues (active), lendings and purchase orders - ordered by number. <see cref="NeedInventoryDocument.DocType"/>:
    /// <c>StockIssue</c> | <c>Lending</c> | <c>PurchaseOrder</c>.</summary>
    Task<IReadOnlyList<NeedInventoryDocument>> GetDocumentsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default);
}
