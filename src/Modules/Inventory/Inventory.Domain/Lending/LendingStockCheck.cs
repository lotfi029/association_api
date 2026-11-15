namespace Inventory.Domain.Lending;

/// <summary>One (item, warehouse) where the D18 invariant does not hold.</summary>
internal sealed record LendingStockGap(Guid ItemId, Guid WarehouseId, decimal Balance, int Units);

/// <summary>
/// INV3 (D18): for a lending item, <c>StockBalances.ActualQty</c> in a warehouse equals the number of its units in that
/// warehouse with status Available, UnderMaintenance or PendingRetirement. OnLoan, Retired, Lost (no warehouse) and Voided
/// units are not in stock. Pure: the caller hands in the balances of the lending items and the in-warehouse unit counts;
/// every key of either side is compared (a missing side is 0).
/// </summary>
internal static class LendingStockCheck
{
    public static bool CountsInStock(LendableUnitStatus status) =>
        status is LendableUnitStatus.Available or LendableUnitStatus.UnderMaintenance or LendableUnitStatus.PendingRetirement;

    public static IReadOnlyList<LendingStockGap> Gaps(
        IEnumerable<(Guid ItemId, Guid WarehouseId, decimal Qty)> balances, IEnumerable<(Guid ItemId, Guid WarehouseId, int Count)> units)
    {
        Dictionary<(Guid, Guid), decimal> b = balances.GroupBy(x => (x.ItemId, x.WarehouseId)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        Dictionary<(Guid, Guid), int> u = units.GroupBy(x => (x.ItemId, x.WarehouseId)).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        return [.. b.Keys.Union(u.Keys)
            .Select(k => new LendingStockGap(k.Item1, k.Item2, b.GetValueOrDefault(k), u.GetValueOrDefault(k)))
            .Where(g => g.Balance != g.Units)
            .OrderBy(g => g.ItemId).ThenBy(g => g.WarehouseId)];
    }
}
