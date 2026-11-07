using Inventory.Contracts;
using Inventory.Domain.Enums;
using Inventory.Domain.Lending;
using Inventory.Domain.Stock;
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
}
