using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Adjustments;

internal sealed class GetAdjustmentsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetAdjustmentsQuery, IReadOnlyList<AdjustmentSummary>>
{
    public async Task<Result<IReadOnlyList<AdjustmentSummary>>> HandleAsync(GetAdjustmentsQuery query, CancellationToken ct = default)
    {
        IQueryable<StockAdjustment> adjustments = db.StockAdjustments.ApplyWarehouseScope(warehouseContext);

        if (query.WarehouseId is { } warehouseId)
        {
            adjustments = adjustments.Where(a => a.WarehouseId == warehouseId);
        }

        if (query.Status is not null && Enum.TryParse(query.Status, out AdjustmentStatus status))
        {
            adjustments = adjustments.Where(a => a.Status == status);
        }

        List<AdjustmentSummary> summaries = await adjustments
            .OrderByDescending(a => a.AdjustmentNumber)
            .Select(a => new AdjustmentSummary(
                a.Id, a.AdjustmentNumber, a.WarehouseId, a.AdjustmentDate, a.Status.ToString(),
                a.Reason.ToString(), a.ReasonText, a.CreatedByEmployeeId, a.ConfirmedByEmployeeId))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<AdjustmentSummary>>(summaries);
    }
}

internal sealed class GetAdjustmentHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetAdjustmentQuery, AdjustmentDetail>
{
    public async Task<Result<AdjustmentDetail>> HandleAsync(GetAdjustmentQuery query, CancellationToken ct = default)
    {
        StockAdjustment? adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == query.Id, ct);
        if (adjustment is null)
        {
            return Result.Failure<AdjustmentDetail>(AdjustmentErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, adjustment.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<AdjustmentDetail>(scope.Error);
        }

        List<AdjustmentItemDetail> items = await db.StockAdjustmentItems
            .Where(i => i.AdjustmentId == adjustment.Id)
            .Select(i => new AdjustmentItemDetail(i.Id, i.ProductId, i.BatchId, i.SystemQuantity, i.CountedQuantity))
            .ToListAsync(ct);

        return Result.Success(new AdjustmentDetail(
            adjustment.Id, adjustment.AdjustmentNumber, adjustment.WarehouseId, adjustment.AdjustmentDate, adjustment.Status.ToString(),
            adjustment.Reason.ToString(), adjustment.ReasonText, adjustment.CreatedByEmployeeId, adjustment.ConfirmedByEmployeeId, items));
    }
}
