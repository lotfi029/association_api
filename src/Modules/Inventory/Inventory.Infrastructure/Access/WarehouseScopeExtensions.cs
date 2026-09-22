using Inventory.Contracts;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Distribution;
using Inventory.Domain.Receiving;
using Inventory.Domain.Returns;
using Inventory.Domain.Stock;
using Inventory.Domain.Transfers;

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
}
