using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Transfers;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Stock;
using Inventory.Domain.Transfers;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Transfers;

internal sealed class CancelTransferValidator : AbstractValidator<CancelTransferCommand>
{
    public CancelTransferValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Transfers.Cancel. FR-TRF-003: a Dispatched transfer cancels by returning
/// the goods to the source (reversing transactions); a Draft transfer never moved anything, so
/// cancelling it is a plain status change with nothing to reverse.</summary>
internal sealed class CancelTransferHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelTransferCommand>
{
    public async Task<Result> HandleAsync(CancelTransferCommand command, CancellationToken ct = default)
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

        if (transfer.Status is not (TransferStatus.Draft or TransferStatus.Dispatched))
        {
            return Result.Failure(TransferErrors.AlreadyReceivedOrCancelled);
        }

        if (transfer.Status == TransferStatus.Dispatched)
        {
            List<StockTransaction> original = await db.StockTransactions
                .Where(t => t.SourceDocumentType == nameof(StockTransfer) && t.SourceDocumentId == transfer.Id && t.TransactionType == StockTransactionType.Transfer)
                .ToListAsync(ct);

            var employeeId = Guid.Parse(currentUser.UserId!);
            DateTime now = timeProvider.GetUtcNow().UtcDateTime;

            foreach (StockTransaction transaction in original)
            {
                await StockEngine.IncrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, -transaction.Quantity, ct);
                StockTransactionWriter.Reverse(db, transaction, now, employeeId);
            }
        }

        transfer.Cancel();

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
