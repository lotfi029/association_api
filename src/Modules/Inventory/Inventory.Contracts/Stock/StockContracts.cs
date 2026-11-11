using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Stock;

/// <summary><paramref name="SupplierId"/>/<paramref name="UnitValue"/> (INV-FIX-2/C5(c)) come
/// from the row's own batch - null for an untracked product's implicit batch that was never
/// attributed to a supplier or given a value (the "(none)"-of-"(none)" case, e.g. stock adjusted
/// in directly rather than received).</summary>
public sealed record StockLevelItem(Guid ProductId, Guid WarehouseId, Guid BatchId, decimal Quantity, Guid? SupplierId, decimal? UnitValue, Guid? UnitOfMeasureId = null);

/// <summary>N2's own minimal slice, just enough to prove <c>ApplyWarehouseScope</c> end to end
/// (the plan's own N2 exit criterion: "a keeper of warehouse A lists stock and sees only A").
/// <b>INV-FIX-4/H1:</b> paging was added here rather than left for N9 - an unpaged, warehouse-wide
/// stock listing has no natural upper bound the way a date-ranged report does.</summary>
/// <summary>LR-FIX-1: <see cref="ProductId"/> narrows to one product (the register-units batch list).</summary>
public sealed record GetStockQuery(Guid? WarehouseId, Guid? SupplierId, int Page, int PageSize, string? Kind = null, Guid? ProductId = null) : IQuery<StockListPage>;

public sealed record StockListPage(IReadOnlyList<StockLevelItem> Items, int TotalCount);

/// <summary>INV-FIX-5/H6. Batches scoped through the <c>StockTransactions</c> LEDGER
/// (<c>Inventory.Transactions.View</c>'s own sibling read), not current <c>Stock</c> rows (C8) -
/// a batch that once moved through a warehouse but has since been fully depleted there still
/// belongs to that warehouse's own traceability surface; a Stock-row-based scope would silently
/// drop it the moment its quantity hits zero.</summary>
public sealed record BatchListRow(Guid BatchId, Guid ProductId, string BatchNumber, DateOnly? ExpiryDate, Guid? SupplierId, decimal? UnitValue, Guid? UnitOfMeasureId = null);
public sealed record BatchListPage(IReadOnlyList<BatchListRow> Items, int TotalCount);
public sealed record GetBatchesQuery(Guid? WarehouseId, Guid? SupplierId, int Page, int PageSize, string? Kind = null) : IQuery<BatchListPage>;

/// <summary>INV-FIX-5/H6. <c>Inventory.Transactions.View</c>'s own read - the identical ledger
/// <c>GetStockMovementReportQuery</c> already exposes under <c>Inventory.Reports.View</c>, reused
/// here rather than duplicated, gated by a different permission for a caller (e.g. a plain
/// keeper) who should see their own warehouse's transaction history without needing the broader
/// Reports permission.</summary>
