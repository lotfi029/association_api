using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Returns;
using Inventory.Domain.Batches;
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

        if (!await db.Products.AnyAsync(p => p.Id == command.ProductId, ct))
        {
            return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.ProductNotFound);
        }

        if (command.BatchId is { } explicitBatchId)
        {
            // INV-FIX-2/C5(a): a ToSupplier return can only give back what THAT supplier gave -
            // an explicit batch must belong to the same supplier as the return, not just the
            // same product. FromBeneficiary has no supplier of its own to check against here.
            bool batchBelongs = stockReturn.Direction == ReturnDirection.ToSupplier
                ? await db.ProductBatches.AnyAsync(b => b.Id == explicitBatchId && b.ProductId == command.ProductId && b.SupplierId == stockReturn.SupplierId, ct)
                : await db.ProductBatches.AnyAsync(b => b.Id == explicitBatchId && b.ProductId == command.ProductId, ct);

            if (!batchBelongs)
            {
                return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.BatchNotFound);
            }

            var explicitLine = StockReturnItem.Create(stockReturn.Id, command.ProductId, explicitBatchId, command.Quantity);
            db.StockReturnItems.Add(explicitLine);
            // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
            stockReturn.MarkLinesChanged();
            await db.SaveChangesAsync(ct);
            return Result.Success<IReadOnlyList<Guid>>([explicitLine.Id]);
        }

        if (stockReturn.Direction == ReturnDirection.FromBeneficiary)
        {
            Guid? issuedBatchId = stockReturn.SourceDistributionId is { } distributionId
                ? await db.DistributionItems
                    .Where(i => i.DistributionId == distributionId && i.ProductId == command.ProductId)
                    .Select(i => (Guid?)i.BatchId)
                    .FirstOrDefaultAsync(ct)
                : null;

            if (issuedBatchId is not { } batchId)
            {
                return Result.Failure<IReadOnlyList<Guid>>(ReturnErrors.BatchNotFound);
            }

            var line = StockReturnItem.Create(stockReturn.Id, command.ProductId, batchId, command.Quantity);
            db.StockReturnItems.Add(line);
            // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
            stockReturn.MarkLinesChanged();
            await db.SaveChangesAsync(ct);
            return Result.Success<IReadOnlyList<Guid>>([line.Id]);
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

        List<StockReturnItem> created = [.. allocation.Lines.Select(line => StockReturnItem.Create(stockReturn.Id, command.ProductId, line.BatchId, line.Quantity))];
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
