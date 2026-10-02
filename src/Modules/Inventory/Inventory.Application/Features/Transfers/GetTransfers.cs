using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Transfers;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Transfers;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Transfers;

/// <summary>INV-FIX-4/M4.</summary>
internal sealed class GetTransfersValidator : AbstractValidator<GetTransfersQuery>
{
    public GetTransfersValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<TransferStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid transfer status.");
}

internal sealed class GetTransfersHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetTransfersQuery, IReadOnlyList<TransferSummary>>
{
    public async Task<Result<IReadOnlyList<TransferSummary>>> HandleAsync(GetTransfersQuery query, CancellationToken ct = default)
    {
        IQueryable<StockTransfer> transfers = db.StockTransfers.ApplyWarehouseScope(warehouseContext)
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind)
            .ApplySupplierFilter(db, query.SupplierId);

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out TransferStatus status))
        {
            transfers = transfers.Where(t => t.Status == status);
        }

        PagedList<TransferSummary> summaries = await transfers
            .OrderByDescending(t => t.TransferNumber).ThenBy(t => t.Id)
            .Select(t => new TransferSummary(
                t.Id, t.TransferNumber, t.SourceWarehouseId, t.DestinationWarehouseId, t.Status.ToString(),
                t.DispatchDate, t.ReceiptDate, t.Notes))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<TransferSummary>>(summaries);
    }
}

internal sealed class GetTransferHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetTransferQuery, TransferDetail>
{
    public async Task<Result<TransferDetail>> HandleAsync(GetTransferQuery query, CancellationToken ct = default)
    {
        StockTransfer? transfer = await db.StockTransfers.FirstOrDefaultAsync(t => t.Id == query.Id, ct);
        if (transfer is null)
        {
            return Result.Failure<TransferDetail>(TransferErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, transfer.SourceWarehouseId, ct);
        if (scope.IsFailure)
        {
            Result destinationScope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, transfer.DestinationWarehouseId, ct);
            if (destinationScope.IsFailure)
            {
                return Result.Failure<TransferDetail>(scope.Error);
            }
        }

        List<TransferItemDetail> items = await db.StockTransferItems
            .Where(i => i.TransferId == transfer.Id)
            .Select(i => new TransferItemDetail(i.Id, i.ProductId, i.BatchId, i.DispatchedQuantity, i.ReceivedQuantity))
            .ToListAsync(ct);

        return Result.Success(new TransferDetail(
            transfer.Id, transfer.TransferNumber, transfer.SourceWarehouseId, transfer.DestinationWarehouseId, transfer.Status.ToString(),
            transfer.DispatchDate, transfer.DispatchedByEmployeeId, transfer.ReceiptDate, transfer.ReceivedByEmployeeId,
            transfer.DiscrepancyReason, transfer.Notes, items));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetTransfersPagingValidator : AbstractValidator<GetTransfersQuery>
{
    public GetTransfersPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
