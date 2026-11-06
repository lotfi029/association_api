using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class CancelDistributionValidator : AbstractValidator<CancelDistributionCommand>
{
    public CancelDistributionValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>Inventory.Distributions.Cancel. FR-DST-010: mandatory reason, reversing transactions
/// returning goods to the batches they came from - the same shape as N6's receipt cancellation,
/// RV3: refused while a return points at it (INV-F1); a Draft is discarded with no stock effect (INV-F6).</summary>
internal sealed class CancelDistributionHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelDistributionCommand>
{
    public async Task<Result> HandleAsync(CancelDistributionCommand command, CancellationToken ct = default)
    {
        // RV3 (INV-F8): lock the row first and read it after - a confirm of a return against this
        // distribution takes the same FOR UPDATE (ConfirmReturnHandler), so the two serialise and the
        // return check below sees whatever the other committed.
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"Distributions\" WHERE \"Id\" = {command.Id} FOR UPDATE")
            .ToListAsync(ct);
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        // RV3 (INV-F6): a Draft is discarded - status only, no stock ever moved for it. A stray Draft
        // used to lock its warehouse's kitchen link (WarehouseKitchenLink.IsLockedAsync) forever.
        if (distribution.Status == DistributionStatus.Draft)
        {
            Result cancelResult2 = distribution.Cancel(command.Reason);
            if (cancelResult2.IsFailure)
            {
                return cancelResult2.Error;
            }

            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        if (distribution.Status != DistributionStatus.Confirmed)
        {
            return Result.Failure(DistributionErrors.NotConfirmed);
        }

        // RV3 (INV-F1): goods returned against this distribution are back on the shelf already -
        // reversing the whole distribution on top would put them there twice (phantom stock). A
        // Confirmed return, or a Draft return with lines (which could still be confirmed), blocks the
        // cancel; a Draft return can now be discarded first (INV-F6).
        bool hasReturns = await db.StockReturns
            .Where(r => r.SourceDistributionId == distribution.Id
                && (r.Status == ReturnStatus.Confirmed
                    || r.Status == ReturnStatus.Draft && db.StockReturnItems.Any(i => i.ReturnId == r.Id)))
            .AnyAsync(ct);
        if (hasReturns)
        {
            return Result.Failure(DistributionErrors.HasReturns);
        }

        List<StockTransaction> original = await db.StockTransactions
            .Where(t => t.SourceDocumentType == nameof(Domain.Distribution.Distribution) && t.SourceDocumentId == distribution.Id && t.TransactionType == StockTransactionType.Distribution)
            .ToListAsync(ct);


        // LR-FIX-2 (D7): stock coming back for a product that has since become lendable would have no units behind it.
        if (await LendableStockGap.AnyLendableAsync(db, [.. original.Where(t => t.Quantity != 0).Select(t => t.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (StockTransaction transaction in original)
        {
            await StockEngine.IncrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, -transaction.Quantity, ct);
            StockTransactionWriter.Reverse(db, transaction, now, employeeId);
        }

        Result cancelResult = distribution.Cancel(command.Reason);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
