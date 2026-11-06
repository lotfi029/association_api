using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Products;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Adjustments;

internal sealed class AddAdjustmentItemValidator : AbstractValidator<AddAdjustmentItemCommand>
{
    public AddAdjustmentItemValidator()
    {
        RuleFor(c => c.AdjustmentId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        // BatchId's own requiredness depends on whether the product is batch-tracked - checked
        // in the handler, where that fact is actually known (INV-FIX-2/C5(b)).
        RuleFor(c => c.CountedQuantity).GreaterThanOrEqualTo(0);
    }
}

/// <summary>Inventory.Adjustments.Create (line management is part of authoring a Draft - no
/// separate <c>.Update</c> permission is declared for Adjustments, FR-PER-INV-001). The system
/// quantity is captured automatically from current <c>Stock</c> at the moment the line is added,
/// never supplied by the caller.
/// <para>
/// <b>INV-FIX-2/C5(b):</b> a batch-tracked product's line names one real batch, exactly as
/// before. An UNTRACKED product's line is per PRODUCT, not per batch - <paramref
/// name="AddAdjustmentItemCommand.BatchId"/> must be null, and <c>SystemQuantity</c> is the SUM of
/// <c>Stock.Quantity</c> across every one of that product's own implicit batches in this
/// warehouse (D1's own per-supplier/unit-value split can give an untracked product several).
/// </para>
/// </summary>
internal sealed class AddAdjustmentItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser) : ICommandHandler<AddAdjustmentItemCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddAdjustmentItemCommand command, CancellationToken ct = default)
    {
        StockAdjustment? adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == command.AdjustmentId, ct);
        if (adjustment is null)
        {
            return Result.Failure<Guid>(AdjustmentErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, adjustment.WarehouseId, InventoryPermissions.Adjustments.Create, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (adjustment.Status != AdjustmentStatus.Draft)
        {
            return Result.Failure<Guid>(AdjustmentErrors.NotDraft);
        }

        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == command.ProductId, ct);
        if (product is null)
        {
            return Result.Failure<Guid>(AdjustmentErrors.ProductNotFound);
        }

        // LR (D12): a lendable product is only lent - never in this document.
        if (product.IsLendable)
        {
            return Result.Failure<Guid>(ProductErrors.IsLendable);
        }

        // RV3 (INV-F5): FR-UOM-002 on the counted quantity.
        if (!await QuantityRules.IsAllowedAsync(db, command.ProductId, command.CountedQuantity, ct))
        {
            return Result.Failure<Guid>(AdjustmentErrors.QuantityMustBeInteger);
        }

        decimal systemQuantity;
        Guid? batchId;

        if (product.IsBatchTracked)
        {
            if (command.BatchId is not { } trackedBatchId)
            {
                return Result.Failure<Guid>(AdjustmentErrors.BatchNotFound);
            }

            if (!await db.ProductBatches.AnyAsync(b => b.Id == trackedBatchId && b.ProductId == command.ProductId, ct))
            {
                return Result.Failure<Guid>(AdjustmentErrors.BatchNotFound);
            }

            batchId = trackedBatchId;
            systemQuantity = await db.Stock
                .Where(s => s.ProductId == command.ProductId && s.WarehouseId == adjustment.WarehouseId && s.BatchId == trackedBatchId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);
        }
        else
        {
            if (command.BatchId is not null)
            {
                return Result.Failure<Guid>(AdjustmentErrors.BatchNotAllowedForUntrackedProduct);
            }

            batchId = null;
            systemQuantity = await db.Stock
                .Where(s => s.ProductId == command.ProductId && s.WarehouseId == adjustment.WarehouseId)
                .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new { s, b })
                .Where(x => x.b.BatchNumber == Inventory.Domain.Batches.ProductBatch.UntrackedBatchNumber)
                .SumAsync(x => (decimal?)x.s.Quantity, ct) ?? 0;
        }

        // INV-FIX-1/B5, INV-FIX-2/C5(b): a second line for the same product (and, for a tracked
        // product, the same batch) on this adjustment would apply the same delta twice at
        // confirm - for an untracked line there is only ever one line PER PRODUCT (BatchId is
        // always null), so the duplicate check is on ProductId alone in that case.
        bool duplicate = batchId is { } b2
            ? await db.StockAdjustmentItems.AnyAsync(i => i.AdjustmentId == adjustment.Id && i.ProductId == command.ProductId && i.BatchId == b2, ct)
            : await db.StockAdjustmentItems.AnyAsync(i => i.AdjustmentId == adjustment.Id && i.ProductId == command.ProductId && i.BatchId == null, ct);
        if (duplicate)
        {
            return Result.Failure<Guid>(AdjustmentErrors.DuplicateLine(command.ProductId, batchId));
        }

        Result<StockAdjustmentItem> itemResult = StockAdjustmentItem.Create(adjustment.Id, command.ProductId, batchId, systemQuantity, command.CountedQuantity).AddTo(db.StockAdjustmentItems);
        if (itemResult.IsFailure)
        {
            return itemResult.Error;
        }

        StockAdjustmentItem item = itemResult.Value!;
        // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
        adjustment.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success(item.Id);
    }
}

internal sealed class RemoveAdjustmentItemValidator : AbstractValidator<RemoveAdjustmentItemCommand>
{
    public RemoveAdjustmentItemValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Adjustments.Create. A real hard delete, the same deliberate BR-007
/// exception as every other Draft line (N6/N7) - nothing has happened to it yet.</summary>
internal sealed class RemoveAdjustmentItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser) : ICommandHandler<RemoveAdjustmentItemCommand>
{
    public async Task<Result> HandleAsync(RemoveAdjustmentItemCommand command, CancellationToken ct = default)
    {
        StockAdjustmentItem? item = await db.StockAdjustmentItems.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return Result.Failure(AdjustmentErrors.ItemNotFound);
        }

        StockAdjustment? adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == item.AdjustmentId, ct);
        if (adjustment is null)
        {
            return Result.Failure(AdjustmentErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, adjustment.WarehouseId, InventoryPermissions.Adjustments.Create, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (adjustment.Status != AdjustmentStatus.Draft)
        {
            return Result.Failure(AdjustmentErrors.NotDraft);
        }

        db.StockAdjustmentItems.Remove(item);
        // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line edit sees a concurrency conflict.
        adjustment.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
