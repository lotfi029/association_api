using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Stock;

/// <summary>Inventory.Stock.View. Scoped via <see cref="WarehouseScopeExtensions.ApplyWarehouseScope"/> -
/// the caller's own scope narrows first, an explicit <see cref="GetStockQuery.WarehouseId"/>
/// narrows further within it, never around it (plan §2.7's convention, proved here first since
/// N9 is where every other list endpoint adopts it).</summary>
internal sealed class GetStockHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetStockQuery, IReadOnlyList<StockLevelItem>>
{
    public async Task<Result<IReadOnlyList<StockLevelItem>>> HandleAsync(GetStockQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Stock.Stock> stock = db.Stock.ApplyWarehouseScope(warehouseContext)
            .ApplyWarehouseFilter(query.WarehouseId)
            .ApplySupplierFilter(db, query.SupplierId);

        // INV-FIX-2/C5(c): SupplierId/UnitValue come from the row's own batch - the join costs
        // nothing extra here since ApplySupplierFilter, above, already joins ProductBatches.
        List<StockLevelItem> items = await stock
            .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new { s, b })
            .OrderBy(x => x.s.ProductId)
            .Select(x => new StockLevelItem(x.s.ProductId, x.s.WarehouseId, x.s.BatchId, x.s.Quantity, x.b.SupplierId, x.b.UnitValue))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<StockLevelItem>>(items);
    }
}
