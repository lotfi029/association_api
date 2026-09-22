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
        IQueryable<Domain.Stock.Stock> stock = db.Stock.ApplyWarehouseScope(warehouseContext);

        if (query.WarehouseId is { } warehouseId)
        {
            stock = stock.Where(s => s.WarehouseId == warehouseId);
        }

        List<StockLevelItem> items = await stock
            .OrderBy(s => s.ProductId)
            .Select(s => new StockLevelItem(s.ProductId, s.WarehouseId, s.BatchId, s.Quantity))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<StockLevelItem>>(items);
    }
}
