using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Stock;

/// <summary>INV-FIX-4/H1.</summary>
internal sealed class GetStockValidator : AbstractValidator<GetStockQuery>
{
    public GetStockValidator() => this.ApplyPagingRules(q => q.Page, q => q.PageSize);
}

/// <summary>Inventory.Stock.View. Scoped via <see cref="WarehouseScopeExtensions.ApplyWarehouseScope"/> -
/// the caller's own scope narrows first, an explicit <see cref="GetStockQuery.WarehouseId"/>
/// narrows further within it, never around it (plan §2.7's convention, proved here first since
/// N9 is where every other list endpoint adopts it).</summary>
internal sealed class GetStockHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetStockQuery, StockListPage>
{
    public async Task<Result<StockListPage>> HandleAsync(GetStockQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Stock.Stock> stock = db.Stock.ApplyWarehouseScope(warehouseContext)
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind)
            .ApplySupplierFilter(db, query.SupplierId)
            .Where(s => query.ProductId == null || s.ProductId == query.ProductId);

        // INV-FIX-2/C5(c): SupplierId/UnitValue come from the row's own batch - the join costs
        // nothing extra here since ApplySupplierFilter, above, already joins ProductBatches.
        var joined = stock.Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new { s, b });

        int totalCount = await joined.CountAsync(ct);
        List<StockLevelItem> items = await joined
            .OrderBy(x => x.s.ProductId).ThenBy(x => x.s.WarehouseId).ThenBy(x => x.s.BatchId)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(x => new StockLevelItem(x.s.ProductId, x.s.WarehouseId, x.s.BatchId, x.s.Quantity, x.b.SupplierId, x.b.UnitValue, x.b.UnitOfMeasureId))
            .ToListAsync(ct);

        return Result.Success(new StockListPage(items, totalCount));
    }
}
