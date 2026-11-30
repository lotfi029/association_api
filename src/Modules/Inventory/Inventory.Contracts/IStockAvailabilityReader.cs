namespace Inventory.Contracts;

/// <summary>SE-2 (sponsor engine): what a warehouse holds of an item, for Finance's program due list. Org-wide by design:
/// Finance passes only the (item, warehouse) pairs on its own programs, and gets quantities and the moving-average rate
/// back - no document, no family, no ledger row.</summary>
public interface IStockAvailabilityReader
{
    Task<IReadOnlyList<StockAvailability>> GetAsync(IReadOnlyCollection<StockKey> keys, CancellationToken ct = default);
}

public sealed record StockKey(Guid ItemId, Guid WarehouseId);

/// <summary><see cref="ActualQty"/> is on hand (stock unit); <see cref="DraftIssueQty"/> is what Draft stock issues from
/// that warehouse already name (held, not yet posted); <see cref="ValuationRate"/> is the moving-average rate (0 when the
/// item never had stock there).</summary>
public sealed record StockAvailability(Guid ItemId, Guid WarehouseId, decimal ActualQty, decimal DraftIssueQty, decimal ValuationRate);
