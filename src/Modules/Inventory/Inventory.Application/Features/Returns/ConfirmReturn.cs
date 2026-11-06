using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Returns;
using Inventory.Domain.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Returns;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Returns;

internal sealed class ConfirmReturnValidator : AbstractValidator<ConfirmReturnCommand>
{
    public ConfirmReturnValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Returns.Confirm. FR-RET-003: otherwise identical in shape to a receipt or
/// distribution confirmation - one transaction, stock moved, one <c>StockTransaction</c> per
/// line.</summary>
internal sealed class ConfirmReturnHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ConfirmReturnCommand>
{
    public async Task<Result> HandleAsync(ConfirmReturnCommand command, CancellationToken ct = default)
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

        if (stockReturn.Status != ReturnStatus.Draft)
        {
            return Result.Failure(ReturnErrors.NotDraft);
        }

        List<StockReturnItem> items = await db.StockReturnItems.Where(i => i.ReturnId == stockReturn.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(ReturnErrors.NoItems);
        }

        // LR-FIX-1 (D12): a line added before the product became lendable is refused here too.
        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        if (stockReturn.Direction == ReturnDirection.FromBeneficiary)
        {
            // INV-FIX-7/R13: lock the source distribution row BEFORE reading the returned-so-far
            // history below - B4's own shape (lock first, read after) applied here. Without this,
            // two concurrent return confirms against the SAME source distribution both read the
            // pre-either-commit "already returned" sum under READ COMMITTED and both pass the cap
            // check, together returning more than was ever distributed. `SourceDistributionId` is
            // always set by the time a FromBeneficiary return has items (R7's own fix rejects
            // adding a line without one), but the null check stays defensive rather than assumed.
            // RV3 (INV-F1): a FromBeneficiary return always names its source (R7); without one it is refused
            // rather than checked against nothing.
            if (stockReturn.SourceDistributionId is not { } sourceDistributionId)
            {
                return Result.Failure(ReturnErrors.SourceNotConfirmed);
            }

            await db.Database
                .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"Distributions\" WHERE \"Id\" = {sourceDistributionId} FOR UPDATE")
                .ToListAsync(ct);

            // RV3 (INV-F1): read AFTER the lock. A cancelled source already gave its goods back - a return
            // against it would add them a second time (phantom stock).
            DistributionStatus sourceStatus = await db.Distributions
                .Where(d => d.Id == sourceDistributionId)
                .Select(d => d.Status)
                .FirstOrDefaultAsync(ct);
            if (sourceStatus != DistributionStatus.Confirmed)
            {
                return Result.Failure(ReturnErrors.SourceNotConfirmed);
            }

            // RV3 (INV-F1): the cap is per (product, batch) OF THE SOURCE DISTRIBUTION - what that
            // distribution issued minus what Confirmed returns against it already took back. The old
            // beneficiary-wide sum let another distribution's quantity cover this one.
            var issued = await db.DistributionItems
                .Where(i => i.DistributionId == sourceDistributionId)
                .GroupBy(i => new { i.ProductId, i.BatchId })
                .Select(g => new { g.Key.ProductId, g.Key.BatchId, Quantity = g.Sum(i => i.Quantity) })
                .ToListAsync(ct);
            var returned = await db.StockReturnItems
                .Join(db.StockReturns.Where(r => r.SourceDistributionId == sourceDistributionId && r.Direction == ReturnDirection.FromBeneficiary && r.Status == ReturnStatus.Confirmed),
                    i => i.ReturnId, r => r.Id, (i, r) => i)
                .GroupBy(i => new { i.ProductId, i.BatchId })
                .Select(g => new { g.Key.ProductId, g.Key.BatchId, Quantity = g.Sum(i => i.Quantity) })
                .ToListAsync(ct);

            foreach (var group in items.GroupBy(i => new { i.ProductId, i.BatchId }))
            {
                decimal issuedQty = issued.Where(x => x.ProductId == group.Key.ProductId && x.BatchId == group.Key.BatchId).Sum(x => x.Quantity);
                decimal returnedQty = returned.Where(x => x.ProductId == group.Key.ProductId && x.BatchId == group.Key.BatchId).Sum(x => x.Quantity);
                if (returnedQty + group.Sum(i => i.Quantity) > issuedQty)
                {
                    return Result.Failure(ReturnErrors.ExceedsDistributedQuantity);
                }
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (StockReturnItem item in items)
        {
            if (stockReturn.Direction == ReturnDirection.FromBeneficiary)
            {
                await StockEngine.IncrementAsync(db, item.ProductId, stockReturn.WarehouseId, item.BatchId, item.Quantity, ct);
            }
            else
            {
                bool decremented = await StockEngine.TryDecrementAsync(db, item.ProductId, stockReturn.WarehouseId, item.BatchId, item.Quantity, ct);
                if (!decremented)
                {
                    return Result.Failure(ReturnErrors.InsufficientStock);
                }
            }

            decimal signedQuantity = stockReturn.Direction == ReturnDirection.FromBeneficiary ? item.Quantity : -item.Quantity;
            StockTransactionWriter.Record(
                db, item.ProductId, stockReturn.WarehouseId, item.BatchId, signedQuantity, StockTransactionType.Return,
                now, nameof(StockReturn), stockReturn.Id, employeeId);
        }

        Result confirmResult = stockReturn.Confirm(employeeId);
        if (confirmResult.IsFailure)
        {
            return confirmResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
