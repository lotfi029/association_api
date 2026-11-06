using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Products;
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

internal sealed class AddReturnItemValidator : AbstractValidator<AddReturnItemCommand>
{
    public AddReturnItemValidator()
    {
        RuleFor(c => c.ReturnId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
    }
}

/// <summary>Inventory.Returns.Create (no <c>.Update</c> permission is declared - Draft authoring
/// is gated on <c>.Create</c>). FR-RET-002: a FromBeneficiary line defaults its batch to the one
/// the source distribution actually issued where known; a ToSupplier line allocates FEFO against
/// current stock unless an explicit <see cref="AddReturnItemCommand.BatchId"/> is given.</summary>
internal sealed class AddReturnItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
    : ICommandHandler<AddReturnItemCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(AddReturnItemCommand command, CancellationToken ct = default)
    {
        StockReturn? stockReturn = await db.StockReturns.FirstOrDefaultAsync(r => r.Id == command.ReturnId, ct);
        if (stockReturn is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, stockReturn.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(scope.Error);
        }

        if (stockReturn.Status != ReturnStatus.Draft)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.NotDraft);
        }

        bool? isLendable = await db.Products.Where(p => p.Id == command.ProductId).Select(p => (bool?)p.IsLendable).FirstOrDefaultAsync(ct);
        if (isLendable is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.ProductNotFound);
        }

        // LR (D12): a lendable product is only lent - never transferred (O1) or returned to a supplier.
        if (isLendable == true)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ProductErrors.IsLendable);
        }

        // RV3 (INV-F5): FR-UOM-002 on return lines (both directions).
        if (!await QuantityRules.IsAllowedAsync(db, command.ProductId, command.Quantity, ct))
        {
            return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.QuantityMustBeInteger);
        }

        // INV-FIX-7/R7: a FromBeneficiary return must follow what the source distribution
        // actually issued, batch by batch - under D1, an untracked product is routinely issued
        // from several implicit batches (e.g. 3 from donor A, 7 from donor B), and crediting the
        // whole returned quantity to whichever batch happened to come back FirstOrDefault
        // misattributes donor stock and value, which is exactly what D1 exists to prevent.
        if (stockReturn.Direction == ReturnDirection.FromBeneficiary)
        {
            if (stockReturn.SourceDistributionId is not { } sourceDistributionId)
            {
                return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.BatchNotFound);
            }

            List<ReturnableBatch> returnable = await ReturnableBatchResolver.GetReturnableBatchesAsync(db, sourceDistributionId, command.ProductId, ct);

            if (command.BatchId is { } explicitBatchId)
            {
                ReturnableBatch? match = returnable.Find(b => b.BatchId == explicitBatchId);
                if (match is null || match.Remaining < command.Quantity)
                {
                    return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.ExceedsDistributedQuantity);
                }

                Result<StockReturnItem> explicitLineResult = StockReturnItem.Create(stockReturn.Id, command.ProductId, explicitBatchId, command.Quantity).AddTo(db.StockReturnItems);
                if (explicitLineResult.IsFailure)
                {
                    return explicitLineResult.Error;
                }

                StockReturnItem explicitLine = explicitLineResult.Value!;
                // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
                stockReturn.MarkLinesChanged();
                await db.SaveChangesAsync(ct);
                return Result.Success<IReadOnlyList<Guid>>([explicitLine.Id]);
            }

            // Latest-issued first (last in, first back) - ordered by when each batch's own
            // distribution line was most recently created, a single distribution's own
            // insertion order since FEFO (H9/R2) can split one product across several batches.
            decimal remainingToReturn = command.Quantity;
            List<StockReturnItem> autoLines = [];
            foreach (ReturnableBatch batch in returnable.OrderByDescending(b => b.LastIssuedAtUtc))
            {
                if (remainingToReturn <= 0)
                {
                    break;
                }

                if (batch.Remaining <= 0)
                {
                    continue;
                }

                decimal take = Math.Min(batch.Remaining, remainingToReturn);
                Result<StockReturnItem> autoLine = StockReturnItem.Create(stockReturn.Id, command.ProductId, batch.BatchId, take);
                if (autoLine.IsFailure)
                {
                    return autoLine.Error;
                }

                autoLines.Add(autoLine.Value!);
                remainingToReturn -= take;
            }

            if (remainingToReturn > 0)
            {
                return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.ExceedsDistributedQuantity);
            }

            db.StockReturnItems.AddRange(autoLines);
            // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
            stockReturn.MarkLinesChanged();
            await db.SaveChangesAsync(ct);
            return Result.Success<IReadOnlyList<Guid>>([.. autoLines.Select(i => i.Id)]);
        }

        if (command.BatchId is { } explicitToSupplierBatchId)
        {
            // INV-FIX-2/C5(a): a ToSupplier return can only give back what THAT supplier gave -
            // an explicit batch must belong to the same supplier as the return, not just the
            // same product.
            bool batchBelongs = await db.ProductBatches.AnyAsync(
                b => b.Id == explicitToSupplierBatchId && b.ProductId == command.ProductId && b.SupplierId == stockReturn.SupplierId, ct);

            if (!batchBelongs)
            {
                return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.BatchNotFound);
            }

            Result<StockReturnItem> explicitLineResult = StockReturnItem.Create(stockReturn.Id, command.ProductId, explicitToSupplierBatchId, command.Quantity).AddTo(db.StockReturnItems);
            if (explicitLineResult.IsFailure)
            {
                return explicitLineResult.Error;
            }

            StockReturnItem explicitLine = explicitLineResult.Value!;
            // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
            stockReturn.MarkLinesChanged();
            await db.SaveChangesAsync(ct);
            return Result.Success<IReadOnlyList<Guid>>([explicitLine.Id]);
        }

        // INV-FIX-2/C5(a): a ToSupplier return only allocates from batches THAT supplier
        // supplied - returning donor 1's stock against donor 2's ledger would misattribute both
        // donors' own history/valuation.
        DateOnly asOf = OrganizationCalendar.Today(timeProvider);
        List<BatchAllocationCandidate> candidates = await db.Stock
            .Where(s => s.ProductId == command.ProductId && s.WarehouseId == stockReturn.WarehouseId && s.Quantity > 0)
            .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new { s, b })
            .Where(x => x.b.SupplierId == stockReturn.SupplierId)
            .Select(x => new BatchAllocationCandidate(x.b.Id, x.b.ExpiryDate, DateOnly.FromDateTime(x.b.CreatedAtUtc), x.s.Quantity))
            .ToListAsync(ct);

        AllocationResult allocation = BatchAllocator.Allocate(candidates, command.Quantity, asOf);
        if (!allocation.IsSufficient)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.InsufficientStock);
        }

        Result<List<StockReturnItem>> createdResult = allocation.Lines.Select(line => StockReturnItem.Create(stockReturn.Id, command.ProductId, line.BatchId, line.Quantity)).Collect();
        if (createdResult.IsFailure)
        {
            return createdResult.Error;
        }

        List<StockReturnItem> created = createdResult.Value!;
        db.StockReturnItems.AddRange(created);
        // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
        stockReturn.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success<IReadOnlyList<Guid>>([.. created.Select(i => i.Id)]);
    }
}

internal sealed class RemoveReturnItemValidator : AbstractValidator<RemoveReturnItemCommand>
{
    public RemoveReturnItemValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Returns.Create. A real hard delete, the same BR-007 exception as every
/// other Draft line - nothing has moved yet.</summary>
internal sealed class RemoveReturnItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<RemoveReturnItemCommand>
{
    public async Task<Result> HandleAsync(RemoveReturnItemCommand command, CancellationToken ct = default)
    {
        StockReturnItem? item = await db.StockReturnItems.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return Result.Failure(ReturnErrors.ItemNotFound);
        }

        StockReturn? stockReturn = await db.StockReturns.FirstOrDefaultAsync(r => r.Id == item.ReturnId, ct);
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

        db.StockReturnItems.Remove(item);
        // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
        stockReturn.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
