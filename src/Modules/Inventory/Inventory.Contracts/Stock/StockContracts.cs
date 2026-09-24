using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Stock;

/// <summary><paramref name="SupplierId"/>/<paramref name="UnitValue"/> (INV-FIX-2/C5(c)) come
/// from the row's own batch - null for an untracked product's implicit batch that was never
/// attributed to a supplier or given a value (the "(none)"-of-"(none)" case, e.g. stock adjusted
/// in directly rather than received).</summary>
public sealed record StockLevelItem(Guid ProductId, Guid WarehouseId, Guid BatchId, decimal Quantity, Guid? SupplierId, decimal? UnitValue);

/// <summary>N2's own minimal slice, just enough to prove <c>ApplyWarehouseScope</c> end to end
/// (the plan's own N2 exit criterion: "a keeper of warehouse A lists stock and sees only A").
/// <b>INV-FIX-4/H1:</b> paging was added here rather than left for N9 - an unpaged, warehouse-wide
/// stock listing has no natural upper bound the way a date-ranged report does.</summary>
public sealed record GetStockQuery(Guid? WarehouseId, Guid? SupplierId, int Page, int PageSize) : IQuery<StockListPage>;

public sealed record StockListPage(IReadOnlyList<StockLevelItem> Items, int TotalCount);
