using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Returns;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Returns;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Returns;

internal sealed class CancelReturnValidator : AbstractValidator<CancelReturnCommand>
{
    public CancelReturnValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>Inventory.Returns.Cancel. Mandatory reason, reversing transactions - the same shape
/// as N6's receipt cancellation, including the "already moved on" backstop (a FromBeneficiary
/// return that already left again, or a ToSupplier return whose stock has since been consumed
/// elsewhere, cannot simply be reversed).</summary>
internal sealed class CancelReturnHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelReturnCommand>
{
    public async Task<Result> HandleAsync(CancelReturnCommand command, CancellationToken ct = default)
    {
        StockReturn? stockReturn = await db.StockReturns.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (stockReturn is null)
        {
            return Result.Failure(ReturnErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, stockReturn.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        // RV3 (INV-F6): a Draft is discarded - status only, no stock ever moved for it. This is also
        // what unblocks a source distribution's cancel (INV-F1) and the warehouse's kitchen link.
        if (stockReturn.Status == ReturnStatus.Draft)
        {
            Result cancelResult2 = stockReturn.Cancel(Guid.Parse(currentUser.UserId!), command.Reason);
            if (cancelResult2.IsFailure)
            {
                return cancelResult2.Error;
            }

            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        if (stockReturn.Status != ReturnStatus.Confirmed)
        {
            return Result.Failure(ReturnErrors.NotConfirmed);
        }

        List<StockTransaction> original = await db.StockTransactions
            .Where(t => t.SourceDocumentType == nameof(StockReturn) && t.SourceDocumentId == stockReturn.Id && t.TransactionType == StockTransactionType.Return)
            .ToListAsync(ct);

        // LR-FIX-2 (D7): stock coming back for a product that has since become lendable would have no units behind it.
        if (await LendableStockGap.AnyLendableAsync(db, [.. original.Where(t => t.Quantity != 0).Select(t => t.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        foreach (StockTransaction transaction in original)
        {
            decimal available = await db.Stock
                .Where(s => s.ProductId == transaction.ProductId && s.WarehouseId == transaction.WarehouseId && s.BatchId == transaction.BatchId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            decimal requiredToReverse = transaction.Quantity > 0 ? transaction.Quantity : 0;
            if (available < requiredToReverse)
            {
                return Result.Failure(ReturnErrors.InsufficientStock);
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (StockTransaction transaction in original)
        {
            if (transaction.Quantity > 0)
            {
                bool decremented = await StockEngine.TryDecrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, transaction.Quantity, ct);
                if (!decremented)
                {
                    return Result.Failure(ReturnErrors.InsufficientStock);
                }
            }
            else
            {
                await StockEngine.IncrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, -transaction.Quantity, ct);
            }

            StockTransactionWriter.Reverse(db, transaction, now, employeeId);
        }

        Result cancelResult = stockReturn.Cancel(employeeId, command.Reason);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
