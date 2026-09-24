using Inventory.Contracts;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Distribution;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Receiving;
using Inventory.Domain.Returns;
using Inventory.Domain.Stock;
using Inventory.Domain.Transfers;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Access;

/// <summary>
/// Design doc §6: mirrors Hr's <c>ScopeExtensions.ApplyScope</c>, with one deliberate difference -
/// <b>no self fallback</b>. A caller acting on their own employee id is always in scope for Hr's
/// scope check (SEC-2/R1); a warehouse has no such "always mine" concept - an employee keeping no
/// warehouse and holding no all-scope permission sees nothing, full stop. Seven overloads, one
/// per entity carrying a <c>WarehouseId</c> (or two, for <see cref="StockTransfer"/>) - matching
/// N2's own plan list exactly, not a generic method, since each entity reaches its warehouse
/// column(s) differently.
/// </summary>
internal static class WarehouseScopeExtensions
{
    public static IQueryable<Stock> ApplyWarehouseScope(this IQueryable<Stock> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(s => warehouseContext.KeptWarehouseIds.Contains(s.WarehouseId));

    public static IQueryable<StockTransaction> ApplyWarehouseScope(this IQueryable<StockTransaction> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(t => warehouseContext.KeptWarehouseIds.Contains(t.WarehouseId));

    public static IQueryable<StockReceipt> ApplyWarehouseScope(this IQueryable<StockReceipt> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(r => warehouseContext.KeptWarehouseIds.Contains(r.WarehouseId));

    public static IQueryable<Distribution> ApplyWarehouseScope(this IQueryable<Distribution> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(d => warehouseContext.KeptWarehouseIds.Contains(d.WarehouseId));

    /// <summary>In scope if EITHER side is kept - a keeper of the source warehouse needs to see a
    /// transfer leaving it, and a keeper of the destination needs to see one arriving.</summary>
    public static IQueryable<StockTransfer> ApplyWarehouseScope(this IQueryable<StockTransfer> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(t =>
                warehouseContext.KeptWarehouseIds.Contains(t.SourceWarehouseId)
                || warehouseContext.KeptWarehouseIds.Contains(t.DestinationWarehouseId));

    public static IQueryable<StockAdjustment> ApplyWarehouseScope(this IQueryable<StockAdjustment> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(a => warehouseContext.KeptWarehouseIds.Contains(a.WarehouseId));

    public static IQueryable<StockReturn> ApplyWarehouseScope(this IQueryable<StockReturn> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(r => warehouseContext.KeptWarehouseIds.Contains(r.WarehouseId));

    /// <summary>K5, an 8th overload - Kitchen K1/K2 already added <see cref="KitchenIssue"/> to
    /// <c>ScopeAnalyzer.cs</c>'s own warehouse-scoped set; this is the first real consumer.</summary>
    public static IQueryable<KitchenIssue> ApplyWarehouseScope(this IQueryable<KitchenIssue> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(i => warehouseContext.KeptWarehouseIds.Contains(i.WarehouseId));

    /// <summary>K6b, a 9th overload - Kitchen K1 already added <see cref="KitchenReturnReceipt"/>
    /// to <c>ScopeAnalyzer.cs</c>'s own warehouse-scoped set; this is the first real consumer.</summary>
    public static IQueryable<KitchenReturnReceipt> ApplyWarehouseScope(this IQueryable<KitchenReturnReceipt> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(r => warehouseContext.KeptWarehouseIds.Contains(r.WarehouseId));

    // Plan §2.7 (owner change, 2026-09-22): every list/report endpoint takes an optional
    // warehouseId/supplierId pair, composing WITH ApplyWarehouseScope above (scope narrows first,
    // an explicit id narrows further within it, never around it) - never a substitute for it.
    // Written once here, applied at every endpoint, rather than re-implemented per handler.

    public static IQueryable<Stock> ApplyWarehouseFilter(this IQueryable<Stock> query, Guid? warehouseId) =>
        warehouseId is null ? query : query.Where(s => s.WarehouseId == warehouseId);

    public static IQueryable<StockTransaction> ApplyWarehouseFilter(this IQueryable<StockTransaction> query, Guid? warehouseId) =>
        warehouseId is null ? query : query.Where(t => t.WarehouseId == warehouseId);

    public static IQueryable<StockReceipt> ApplyWarehouseFilter(this IQueryable<StockReceipt> query, Guid? warehouseId) =>
        warehouseId is null ? query : query.Where(r => r.WarehouseId == warehouseId);

    public static IQueryable<Distribution> ApplyWarehouseFilter(this IQueryable<Distribution> query, Guid? warehouseId) =>
        warehouseId is null ? query : query.Where(d => d.WarehouseId == warehouseId);

    /// <summary>Matches EITHER side, same reasoning as <see cref="ApplyWarehouseScope(IQueryable{StockTransfer}, IWarehouseContext)"/>.</summary>
    public static IQueryable<StockTransfer> ApplyWarehouseFilter(this IQueryable<StockTransfer> query, Guid? warehouseId) =>
        warehouseId is null
            ? query
            : query.Where(t => t.SourceWarehouseId == warehouseId || t.DestinationWarehouseId == warehouseId);

    public static IQueryable<StockAdjustment> ApplyWarehouseFilter(this IQueryable<StockAdjustment> query, Guid? warehouseId) =>
        warehouseId is null ? query : query.Where(a => a.WarehouseId == warehouseId);

    public static IQueryable<StockReturn> ApplyWarehouseFilter(this IQueryable<StockReturn> query, Guid? warehouseId) =>
        warehouseId is null ? query : query.Where(r => r.WarehouseId == warehouseId);

    // supplierId (the donor/vendor): filters through the row's own SupplierId where it carries
    // one directly (StockReceipt, StockReturn), or through the batch's originating supplier
    // (ProductBatch.SupplierId) where the row only carries a BatchId - Stock and StockTransaction
    // directly, everything else via its own item table. A batch-join filter needs the DbContext
    // itself (no second IQueryable is otherwise reachable from an extension method), so those
    // overloads take one explicitly, matching this module's own established inline-join shape
    // (e.g. StockReports.cs's own `db.Products.Any(...)` category filters).

    public static IQueryable<Stock> ApplySupplierFilter(this IQueryable<Stock> query, InventoryDbContext db, Guid? supplierId) =>
        supplierId is null ? query : query.Where(s => db.ProductBatches.Any(b => b.Id == s.BatchId && b.SupplierId == supplierId));

    public static IQueryable<StockTransaction> ApplySupplierFilter(this IQueryable<StockTransaction> query, InventoryDbContext db, Guid? supplierId) =>
        supplierId is null ? query : query.Where(t => db.ProductBatches.Any(b => b.Id == t.BatchId && b.SupplierId == supplierId));

    public static IQueryable<StockReceipt> ApplySupplierFilter(this IQueryable<StockReceipt> query, Guid? supplierId) =>
        supplierId is null ? query : query.Where(r => r.SupplierId == supplierId);

    public static IQueryable<Distribution> ApplySupplierFilter(this IQueryable<Distribution> query, InventoryDbContext db, Guid? supplierId) =>
        supplierId is null
            ? query
            : query.Where(d => db.DistributionItems.Any(i => i.DistributionId == d.Id && db.ProductBatches.Any(b => b.Id == i.BatchId && b.SupplierId == supplierId)));

    public static IQueryable<StockTransfer> ApplySupplierFilter(this IQueryable<StockTransfer> query, InventoryDbContext db, Guid? supplierId) =>
        supplierId is null
            ? query
            : query.Where(t => db.StockTransferItems.Any(i => i.TransferId == t.Id && db.ProductBatches.Any(b => b.Id == i.BatchId && b.SupplierId == supplierId)));

    // INV-FIX-7/R12: filters through the STOCK LEDGER (StockTransactions whose source document is
    // this adjustment), not StockAdjustmentItems - an untracked product's own line has BatchId
    // null (INV-FIX-2/C5(b)'s product-level counting), so joining item-to-batch directly silently
    // dropped every untracked-product line from a supplier filter. Every line, tracked or not, does
    // write at least one real StockTransaction with a real (never null) BatchId once confirmed
    // (ApplyUntrackedProductCountAsync writes one per implicit batch actually touched), so the
    // ledger sees what the line-to-batch join could not.
    // AMS0002-exempt: this correlated subquery is keyed to `a.Id`, an individual StockAdjustment
    // the CALLER's own outer query has already narrowed with ApplyWarehouseScope (every caller of
    // this overload chains it first, matching this file's own established shape) - it can never
    // surface a StockTransaction belonging to an adjustment outside the caller's scope, only ever
    // confirm/deny a supplier match against one already in view.
#pragma warning disable AMS0002 // a per-row correlated check against an already scope-narrowed adjustment id, not an independent scan - see comment above
    public static IQueryable<StockAdjustment> ApplySupplierFilter(this IQueryable<StockAdjustment> query, InventoryDbContext db, Guid? supplierId) =>
        supplierId is null
            ? query
            : query.Where(a => db.StockTransactions.Any(t =>
                t.SourceDocumentType == nameof(StockAdjustment) && t.SourceDocumentId == a.Id
                && db.ProductBatches.Any(b => b.Id == t.BatchId && b.SupplierId == supplierId)));
#pragma warning restore AMS0002

    public static IQueryable<StockReturn> ApplySupplierFilter(this IQueryable<StockReturn> query, Guid? supplierId) =>
        supplierId is null ? query : query.Where(r => r.SupplierId == supplierId);
}
