using Inventory.Contracts;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Lending;
using Inventory.Domain.Receiving;
using Inventory.Domain.Returns;
using Inventory.Domain.Stock;
using Inventory.Domain.Transfers;
using Inventory.Domain.Warehouses;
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
            : query.Where(s => warehouseContext.ScopedWarehouseIds.Contains(s.WarehouseId));

    public static IQueryable<StockTransaction> ApplyWarehouseScope(this IQueryable<StockTransaction> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(t => warehouseContext.ScopedWarehouseIds.Contains(t.WarehouseId));

    public static IQueryable<StockReceipt> ApplyWarehouseScope(this IQueryable<StockReceipt> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(r => warehouseContext.ScopedWarehouseIds.Contains(r.WarehouseId));

    public static IQueryable<Distribution> ApplyWarehouseScope(this IQueryable<Distribution> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(d => warehouseContext.ScopedWarehouseIds.Contains(d.WarehouseId));

    /// <summary>In scope if EITHER side is kept - a keeper of the source warehouse needs to see a
    /// transfer leaving it, and a keeper of the destination needs to see one arriving.</summary>
    public static IQueryable<StockTransfer> ApplyWarehouseScope(this IQueryable<StockTransfer> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(t =>
                warehouseContext.ScopedWarehouseIds.Contains(t.SourceWarehouseId)
                || warehouseContext.ScopedWarehouseIds.Contains(t.DestinationWarehouseId));

    /// <summary>INV2 §2.7: an entry is visible when its source OR its target warehouse is in scope (a transfer from either
    /// side, a receipt by its target, an issue by its source).</summary>
    public static IQueryable<Inventory.Domain.StockEntries.StockEntry> ApplyWarehouseScope(
        this IQueryable<Inventory.Domain.StockEntries.StockEntry> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(e =>
                e.SourceWarehouseId != null && warehouseContext.ScopedWarehouseIds.Contains(e.SourceWarehouseId.Value)
                || e.TargetWarehouseId != null && warehouseContext.ScopedWarehouseIds.Contains(e.TargetWarehouseId.Value));

    /// <summary>INV2 §2.7: a count is visible when its warehouse is in scope.</summary>
    public static IQueryable<Inventory.Domain.StockCounts.StockCount> ApplyWarehouseScope(
        this IQueryable<Inventory.Domain.StockCounts.StockCount> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(c => warehouseContext.ScopedWarehouseIds.Contains(c.WarehouseId));

    public static IQueryable<StockAdjustment> ApplyWarehouseScope(this IQueryable<StockAdjustment> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(a => warehouseContext.ScopedWarehouseIds.Contains(a.WarehouseId));

    public static IQueryable<StockReturn> ApplyWarehouseScope(this IQueryable<StockReturn> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(r => warehouseContext.ScopedWarehouseIds.Contains(r.WarehouseId));

    /// <summary>K5, an 8th overload - Kitchen K1/K2 already added <see cref="KitchenIssue"/> to
    /// <c>ScopeAnalyzer.cs</c>'s own warehouse-scoped set; this is the first real consumer.</summary>
    public static IQueryable<KitchenIssue> ApplyWarehouseScope(this IQueryable<KitchenIssue> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(i => warehouseContext.ScopedWarehouseIds.Contains(i.WarehouseId));

    /// <summary>K6b, a 9th overload - Kitchen K1 already added <see cref="KitchenReturnReceipt"/>
    /// to <c>ScopeAnalyzer.cs</c>'s own warehouse-scoped set; this is the first real consumer.</summary>
    public static IQueryable<KitchenReturnReceipt> ApplyWarehouseScope(this IQueryable<KitchenReturnReceipt> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(r => warehouseContext.ScopedWarehouseIds.Contains(r.WarehouseId));

    // Plan §2.7 (owner change, 2026-09-22): every list/report endpoint takes an optional
    // warehouseId/supplierId pair, composing WITH ApplyWarehouseScope above (scope narrows first,
    // an explicit id narrows further within it, never around it) - never a substitute for it.
    // Written once here, applied at every endpoint, rather than re-implemented per handler.

    /// <summary>KS-A2 (P8): purchase orders are narrowed by their warehouse like every other document.</summary>
    public static IQueryable<Domain.Purchasing.PurchaseOrder> ApplyWarehouseScope(this IQueryable<Domain.Purchasing.PurchaseOrder> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(p => warehouseContext.ScopedWarehouseIds.Contains(p.WarehouseId));

    /// <summary>LR (plan §6): a lending is narrowed by its issuing warehouse.</summary>
    public static IQueryable<Lending> ApplyWarehouseScope(this IQueryable<Lending> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(l => warehouseContext.ScopedWarehouseIds.Contains(l.WarehouseId));

    /// <summary>LR: a lending return is narrowed by the warehouse that received it OR the lending's issuing warehouse, so
    /// the issuing keeper still sees a unit returned to another warehouse.</summary>
    public static IQueryable<LendingReturn> ApplyWarehouseScope(this IQueryable<LendingReturn> query, IQueryable<Lending> lendings, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(r => warehouseContext.ScopedWarehouseIds.Contains(r.WarehouseId)
                || lendings.Any(l => l.Id == r.LendingId && warehouseContext.ScopedWarehouseIds.Contains(l.WarehouseId)));

    public static IQueryable<RetirementRequest> ApplyWarehouseScope(this IQueryable<RetirementRequest> query, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(r => warehouseContext.ScopedWarehouseIds.Contains(r.WarehouseId));

    /// <summary>LR (plan §6): a unit by its current warehouse; a unit on loan by the warehouse of its OPEN lending; a unit with
    /// no warehouse and no open lending (lost pending retirement, retired) by the warehouse of its latest retirement request
    /// (LR-FIX-1 - a history-only lending no longer widens it). Reads the unit's own lending / retirement rows only.</summary>
#pragma warning disable AMS0002 // this method IS the scope gate - it narrows by the unit's own lending / retirement rows (INV-FIX-7/R12 shape)
    public static IQueryable<LendableUnit> ApplyWarehouseScope(this IQueryable<LendableUnit> query, InventoryDbContext db, IWarehouseContext warehouseContext) =>
        warehouseContext.HasAllWarehouses
            ? query
            : query.Where(u => u.WarehouseId != null
                ? warehouseContext.ScopedWarehouseIds.Contains(u.WarehouseId.Value)
                : u.Status == LendableUnitStatus.OnLoan
                    ? db.LendingItems.Where(i => i.UnitId == u.Id && i.HandedOverAtUtc != null && i.ClosedAtUtc == null)
                        .Join(db.Lendings, i => i.LendingId, l => l.Id, (i, l) => l.WarehouseId)
                        .Any(w => warehouseContext.ScopedWarehouseIds.Contains(w))
                    : db.RetirementRequestItems.Where(ri => ri.UnitId == u.Id)
                        .Join(db.RetirementRequests, ri => ri.RequestId, r => r.Id, (ri, r) => new { r.WarehouseId, r.RequestedAtUtc, r.Id })
                        .OrderByDescending(r => r.RequestedAtUtc).ThenByDescending(r => r.Id).Take(1)
                        .Any(r => warehouseContext.ScopedWarehouseIds.Contains(r.WarehouseId)));
#pragma warning restore AMS0002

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

    /// <summary>INV2-S4: either side of the entry (source or target), like its scope.</summary>
    public static IQueryable<Inventory.Domain.StockEntries.StockEntry> ApplyWarehouseFilter(this IQueryable<Inventory.Domain.StockEntries.StockEntry> query, Guid? warehouseId) =>
        warehouseId is null ? query : query.Where(e => e.SourceWarehouseId == warehouseId || e.TargetWarehouseId == warehouseId);

    public static IQueryable<Inventory.Domain.StockCounts.StockCount> ApplyWarehouseFilter(this IQueryable<Inventory.Domain.StockCounts.StockCount> query, Guid? warehouseId) =>
        warehouseId is null ? query : query.Where(c => c.WarehouseId == warehouseId);

    public static IQueryable<Inventory.Domain.StockEntries.StockEntry> ApplyWarehouseFilter(
        this IQueryable<Inventory.Domain.StockEntries.StockEntry> query, Guid? warehouseId, IQueryable<Warehouse> warehouses, string? kind) =>
        KindIds(warehouseId, kind, warehouses) is { } ids
            ? query.ApplyWarehouseFilter(warehouseId).Where(e => e.SourceWarehouseId != null && ids.Contains(e.SourceWarehouseId.Value)
                || e.TargetWarehouseId != null && ids.Contains(e.TargetWarehouseId.Value))
            : query.ApplyWarehouseFilter(warehouseId);

    public static IQueryable<Inventory.Domain.StockCounts.StockCount> ApplyWarehouseFilter(
        this IQueryable<Inventory.Domain.StockCounts.StockCount> query, Guid? warehouseId, IQueryable<Warehouse> warehouses, string? kind) =>
        KindIds(warehouseId, kind, warehouses) is { } ids ? query.ApplyWarehouseFilter(warehouseId).Where(c => ids.Contains(c.WarehouseId)) : query.ApplyWarehouseFilter(warehouseId);

    // KS-A1 (S3): the main inventory excludes kitchen stores by default. The same warehouse filter,
    // plus a `kind` (Main | Kitchen | All, default Main) that applies only when no explicit warehouse
    // id was given - passing a kitchen store's own id returns it (the caller's scope still decides
    // whether they see it). One overload per entity, next to the plain ones above.

    public static IQueryable<Stock> ApplyWarehouseFilter(this IQueryable<Stock> query, Guid? warehouseId, IQueryable<Warehouse> warehouses, string? kind) =>
        KindIds(warehouseId, kind, warehouses) is { } ids ? query.ApplyWarehouseFilter(warehouseId).Where(s => ids.Contains(s.WarehouseId)) : query.ApplyWarehouseFilter(warehouseId);

    public static IQueryable<StockTransaction> ApplyWarehouseFilter(this IQueryable<StockTransaction> query, Guid? warehouseId, IQueryable<Warehouse> warehouses, string? kind) =>
        KindIds(warehouseId, kind, warehouses) is { } ids ? query.ApplyWarehouseFilter(warehouseId).Where(t => ids.Contains(t.WarehouseId)) : query.ApplyWarehouseFilter(warehouseId);

    public static IQueryable<StockReceipt> ApplyWarehouseFilter(this IQueryable<StockReceipt> query, Guid? warehouseId, IQueryable<Warehouse> warehouses, string? kind) =>
        KindIds(warehouseId, kind, warehouses) is { } ids ? query.ApplyWarehouseFilter(warehouseId).Where(r => ids.Contains(r.WarehouseId)) : query.ApplyWarehouseFilter(warehouseId);

    /// <summary>Either side of the transfer, as with the plain filter.</summary>
    public static IQueryable<StockTransfer> ApplyWarehouseFilter(this IQueryable<StockTransfer> query, Guid? warehouseId, IQueryable<Warehouse> warehouses, string? kind) =>
        KindIds(warehouseId, kind, warehouses) is { } ids
            ? query.ApplyWarehouseFilter(warehouseId).Where(t => ids.Contains(t.SourceWarehouseId) || ids.Contains(t.DestinationWarehouseId))
            : query.ApplyWarehouseFilter(warehouseId);

    public static IQueryable<StockAdjustment> ApplyWarehouseFilter(this IQueryable<StockAdjustment> query, Guid? warehouseId, IQueryable<Warehouse> warehouses, string? kind) =>
        KindIds(warehouseId, kind, warehouses) is { } ids ? query.ApplyWarehouseFilter(warehouseId).Where(a => ids.Contains(a.WarehouseId)) : query.ApplyWarehouseFilter(warehouseId);

    public static IQueryable<StockReturn> ApplyWarehouseFilter(this IQueryable<StockReturn> query, Guid? warehouseId, IQueryable<Warehouse> warehouses, string? kind) =>
        KindIds(warehouseId, kind, warehouses) is { } ids ? query.ApplyWarehouseFilter(warehouseId).Where(r => ids.Contains(r.WarehouseId)) : query.ApplyWarehouseFilter(warehouseId);

    /// <summary>The warehouse ids <paramref name="kind"/> keeps, or null for "no kind filter" (an explicit
    /// warehouse id, or <c>All</c>).</summary>
    public static IQueryable<Guid>? KindIds(Guid? warehouseId, string? kind, IQueryable<Warehouse> warehouses) =>
        warehouseId is not null
            ? null
            : WarehouseKinds.Parse(kind) switch
            {
                WarehouseKind.Main => warehouses.Where(w => w.KitchenId == null).Select(w => w.Id),
                WarehouseKind.Kitchen => warehouses.Where(w => w.KitchenId != null).Select(w => w.Id),
                _ => null,
            };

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
