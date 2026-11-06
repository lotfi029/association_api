using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Transfers;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Transfers;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Transfers;

internal sealed class DispatchTransferValidator : AbstractValidator<DispatchTransferCommand>
{
    public DispatchTransferValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Transfers.Dispatch. FR-TRF-001/003: the goods leave the source now - stock
/// decremented, one <see cref="Domain.Stock.StockTransaction"/> per line at the source warehouse.
/// The quantity is in transit from here until <see cref="ReceiveTransferHandler"/> (ADR-INV-004) -
/// no increment anywhere yet.</summary>
internal sealed class DispatchTransferHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<DispatchTransferCommand>
{
    public async Task<Result> HandleAsync(DispatchTransferCommand command, CancellationToken ct = default)
    {
        StockTransfer? transfer = await db.StockTransfers.FirstOrDefaultAsync(t => t.Id == command.Id, ct);
        if (transfer is null)
        {
            return Result.Failure(TransferErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, transfer.SourceWarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (transfer.Status != TransferStatus.Draft)
        {
            return Result.Failure(TransferErrors.NotDraft);
        }

        List<StockTransferItem> items = await db.StockTransferItems.Where(i => i.TransferId == transfer.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(TransferErrors.NoItems);
        }

        // LR-FIX-1 (D12): a line added before the product became lendable is refused here too.
        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTimeOffset utcNow = timeProvider.GetUtcNow();
        DateTime now = utcNow.UtcDateTime;
        DateOnly today = OrganizationCalendar.ToLocalDate(utcNow);

        foreach (StockTransferItem item in items)
        {
            bool decremented = await StockEngine.TryDecrementAsync(db, item.ProductId, transfer.SourceWarehouseId, item.BatchId, item.DispatchedQuantity, ct);
            if (!decremented)
            {
                return Result.Failure(TransferErrors.InsufficientStock);
            }

            StockTransactionWriter.Record(
                db, item.ProductId, transfer.SourceWarehouseId, item.BatchId, -item.DispatchedQuantity, StockTransactionType.Transfer,
                now, nameof(StockTransfer), transfer.Id, employeeId);
        }

        Result dispatchResult = transfer.Dispatch(today, employeeId);
        if (dispatchResult.IsFailure)
        {
            return dispatchResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
