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

        if (stockReturn.Direction == ReturnDirection.FromBeneficiary)
        {
            // INV-FIX-7/R13: lock the source distribution row BEFORE reading the returned-so-far
            // history below - B4's own shape (lock first, read after) applied here. Without this,
            // two concurrent return confirms against the SAME source distribution both read the
            // pre-either-commit "already returned" sum under READ COMMITTED and both pass the cap
            // check, together returning more than was ever distributed. `SourceDistributionId` is
            // always set by the time a FromBeneficiary return has items (R7's own fix rejects
            // adding a line without one), but the null check stays defensive rather than assumed.
            if (stockReturn.SourceDistributionId is { } sourceDistributionId)
            {
                await db.Database
                    .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"Distributions\" WHERE \"Id\" = {sourceDistributionId} FOR UPDATE")
                    .ToListAsync(ct);
            }

            foreach (IGrouping<Guid, StockReturnItem> group in items.GroupBy(i => i.ProductId))
            {
                decimal totalDistributed = await db.DistributionItems
                    .Where(i => i.ProductId == group.Key)
                    .Join(db.Distributions.Where(d => d.BeneficiaryId == stockReturn.BeneficiaryId && d.Status == DistributionStatus.Confirmed), i => i.DistributionId, d => d.Id, (i, d) => i.Quantity)
                    .SumAsync(ct);

                decimal alreadyReturned = await db.StockReturnItems
                    .Where(i => i.ProductId == group.Key)
                    .Join(db.StockReturns.Where(r => r.BeneficiaryId == stockReturn.BeneficiaryId && r.Direction == ReturnDirection.FromBeneficiary && r.Status == ReturnStatus.Confirmed), i => i.ReturnId, r => r.Id, (i, r) => i.Quantity)
                    .SumAsync(ct);

                decimal thisReturnQuantity = group.Sum(i => i.Quantity);
                if (alreadyReturned + thisReturnQuantity > totalDistributed)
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

        stockReturn.Confirm(employeeId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
