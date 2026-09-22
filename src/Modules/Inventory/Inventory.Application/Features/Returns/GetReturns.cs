using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Returns;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Returns;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Returns;

internal sealed class GetReturnsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetReturnsQuery, IReadOnlyList<ReturnSummary>>
{
    public async Task<Result<IReadOnlyList<ReturnSummary>>> HandleAsync(GetReturnsQuery query, CancellationToken ct = default)
    {
        IQueryable<StockReturn> returns = db.StockReturns.ApplyWarehouseScope(warehouseContext);

        if (query.WarehouseId is { } warehouseId)
        {
            returns = returns.Where(r => r.WarehouseId == warehouseId);
        }

        if (query.Status is not null && Enum.TryParse(query.Status, out ReturnStatus status))
        {
            returns = returns.Where(r => r.Status == status);
        }

        List<ReturnSummary> summaries = await returns
            .OrderByDescending(r => r.ReturnNumber)
            .Select(r => new ReturnSummary(
                r.Id, r.ReturnNumber, r.Direction.ToString(), r.BeneficiaryId, r.SupplierId, r.WarehouseId,
                r.ReturnDate, r.Status.ToString(), r.Reason, r.Notes))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<ReturnSummary>>(summaries);
    }
}

internal sealed class GetReturnHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetReturnQuery, ReturnDetail>
{
    public async Task<Result<ReturnDetail>> HandleAsync(GetReturnQuery query, CancellationToken ct = default)
    {
        StockReturn? stockReturn = await db.StockReturns.FirstOrDefaultAsync(r => r.Id == query.Id, ct);
        if (stockReturn is null)
        {
            return Result.Failure<ReturnDetail>(ReturnErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, stockReturn.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ReturnDetail>(scope.Error);
        }

        List<ReturnItemDetail> items = await db.StockReturnItems
            .Where(i => i.ReturnId == stockReturn.Id)
            .Select(i => new ReturnItemDetail(i.Id, i.ProductId, i.BatchId, i.Quantity))
            .ToListAsync(ct);

        return Result.Success(new ReturnDetail(
            stockReturn.Id, stockReturn.ReturnNumber, stockReturn.Direction.ToString(), stockReturn.BeneficiaryId, stockReturn.SupplierId,
            stockReturn.WarehouseId, stockReturn.ReturnDate, stockReturn.Status.ToString(), stockReturn.Reason, stockReturn.PerformedByEmployeeId,
            stockReturn.SourceDistributionId, stockReturn.ConfirmedByEmployeeId, stockReturn.CancelledByEmployeeId, stockReturn.CancelReason,
            stockReturn.Notes, items));
    }
}
