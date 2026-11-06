using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Products;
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

internal sealed class AddTransferItemValidator : AbstractValidator<AddTransferItemCommand>
{
    public AddTransferItemValidator()
    {
        RuleFor(c => c.TransferId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
    }
}

/// <summary>Inventory.Transfers.Create (no <c>.Update</c> permission is declared - Draft
/// authoring is gated on <c>.Create</c>). FEFO-allocated against the source warehouse's current
/// stock, the same shape as N7's Distribution lines - no explicit batch override for a
/// transfer.</summary>
internal sealed class AddTransferItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
    : ICommandHandler<AddTransferItemCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(AddTransferItemCommand command, CancellationToken ct = default)
    {
        StockTransfer? transfer = await db.StockTransfers.FirstOrDefaultAsync(t => t.Id == command.TransferId, ct);
        if (transfer is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(TransferErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, transfer.SourceWarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(scope.Error);
        }

        if (transfer.Status != TransferStatus.Draft)
        {
            return Result.Failure<IReadOnlyList<Guid>>(TransferErrors.NotDraft);
        }

        bool? isLendable = await db.Products.Where(p => p.Id == command.ProductId).Select(p => (bool?)p.IsLendable).FirstOrDefaultAsync(ct);
        if (isLendable is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(TransferErrors.ProductNotFound);
        }

        // LR (D12): a lendable product is only lent - never transferred (O1) or returned to a supplier.
        if (isLendable == true)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ProductErrors.IsLendable);
        }

        // RV3 (INV-F5): FR-UOM-002 on transfer lines.
        if (!await QuantityRules.IsAllowedAsync(db, command.ProductId, command.Quantity, ct))
        {
            return Result.Failure<IReadOnlyList<Guid>>(TransferErrors.QuantityMustBeInteger);
        }

        DateOnly asOf = OrganizationCalendar.Today(timeProvider);
        List<BatchAllocationCandidate> candidates = await db.Stock
            .Where(s => s.ProductId == command.ProductId && s.WarehouseId == transfer.SourceWarehouseId && s.Quantity > 0)
            .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new BatchAllocationCandidate(b.Id, b.ExpiryDate, DateOnly.FromDateTime(b.CreatedAtUtc), s.Quantity))
            .ToListAsync(ct);

        AllocationResult allocation = BatchAllocator.Allocate(candidates, command.Quantity, asOf);
        if (!allocation.IsSufficient)
        {
            return Result.Failure<IReadOnlyList<Guid>>(TransferErrors.InsufficientStock);
        }

        Result<List<StockTransferItem>> createdResult = allocation.Lines.Select(line => StockTransferItem.Create(transfer.Id, command.ProductId, line.BatchId, line.Quantity)).Collect();
        if (createdResult.IsFailure)
        {
            return createdResult.Error;
        }

        List<StockTransferItem> created = createdResult.Value!;
        db.StockTransferItems.AddRange(created);
        // INV-FIX-1/H9: bump the header's own xmin so a Dispatch/Cancel racing this line edit sees a concurrency conflict.
        transfer.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success<IReadOnlyList<Guid>>([.. created.Select(i => i.Id)]);
    }
}

internal sealed class RemoveTransferItemValidator : AbstractValidator<RemoveTransferItemCommand>
{
    public RemoveTransferItemValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Transfers.Create. A real hard delete, the same BR-007 exception as every
/// other Draft line - nothing has moved yet.</summary>
internal sealed class RemoveTransferItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<RemoveTransferItemCommand>
{
    public async Task<Result> HandleAsync(RemoveTransferItemCommand command, CancellationToken ct = default)
    {
        StockTransferItem? item = await db.StockTransferItems.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return Result.Failure(TransferErrors.ItemNotFound);
        }

        StockTransfer? transfer = await db.StockTransfers.FirstOrDefaultAsync(t => t.Id == item.TransferId, ct);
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

        db.StockTransferItems.Remove(item);
        // INV-FIX-1/H9: bump the header's own xmin so a Dispatch/Cancel racing this line edit sees a concurrency conflict.
        transfer.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
