using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Stock;

/// <summary><paramref name="SupplierId"/>/<paramref name="UnitValue"/> (INV-FIX-2/C5(c)) come
/// from the row's own batch - null for an untracked product's implicit batch that was never
/// attributed to a supplier or given a value (the "(none)"-of-"(none)" case, e.g. stock adjusted
/// in directly rather than received).</summary>
public sealed record StockLevelItem(Guid ProductId, Guid WarehouseId, Guid BatchId, decimal Quantity, Guid? SupplierId, decimal? UnitValue);

/// <summary>N2's own minimal slice, just enough to prove <c>ApplyWarehouseScope</c> end to end
/// (the plan's own N2 exit criterion: "a keeper of warehouse A lists stock and sees only A"). The
/// full stock query surface (filters, paging, the warehouseId/supplierId convention of plan §2.7)
/// is N9's job; this one query exists now because the scope mechanism has nothing else to prove
/// itself against yet - N1 shipped an empty table.</summary>
public sealed record GetStockQuery(Guid? WarehouseId, Guid? SupplierId) : IQuery<IReadOnlyList<StockLevelItem>>;
