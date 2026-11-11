using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Stock;
using Inventory.Domain.Batches;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Stock;

/// <summary>INV-FIX-5/H6.</summary>
internal sealed class GetBatchesValidator : AbstractValidator<GetBatchesQuery>
{
    public GetBatchesValidator() => this.ApplyPagingRules(q => q.Page, q => q.PageSize);
}

/// <summary>Inventory.Batches.View. Scoped through the <c>StockTransactions</c> ledger (C8), not
/// current <c>Stock</c> rows - see <see cref="GetBatchesQuery"/>'s own doc comment.</summary>
internal sealed class GetBatchesHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetBatchesQuery, BatchListPage>
{
    public async Task<Result<BatchListPage>> HandleAsync(GetBatchesQuery query, CancellationToken ct = default)
    {
        IQueryable<Guid> scopedBatchIds = db.StockTransactions.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind)
            .Select(t => t.BatchId)
            .Distinct();

        IQueryable<ProductBatch> batches = db.ProductBatches.AsNoTracking().Where(b => scopedBatchIds.Contains(b.Id));
        if (query.SupplierId is { } supplierId)
        {
            batches = batches.Where(b => b.SupplierId == supplierId);
        }

        int totalCount = await batches.CountAsync(ct);
        List<BatchListRow> items = await batches
            .OrderBy(b => b.ProductId).ThenBy(b => b.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(b => new BatchListRow(b.Id, b.ProductId, b.BatchNumber, b.ExpiryDate, b.SupplierId, b.UnitValue, b.UnitOfMeasureId))
            .ToListAsync(ct);

        return Result.Success(new BatchListPage(items, totalCount));
    }
}
