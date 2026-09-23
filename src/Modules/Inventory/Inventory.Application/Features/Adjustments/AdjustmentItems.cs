using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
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
        RuleFor(c => c.BatchId).NotEmpty();
        RuleFor(c => c.CountedQuantity).GreaterThanOrEqualTo(0);
    }
}

/// <summary>Inventory.Adjustments.Create (line management is part of authoring a Draft - no
/// separate <c>.Update</c> permission is declared for Adjustments, FR-PER-INV-001). The system
/// quantity is captured automatically from current <c>Stock</c> at the moment the line is added,
/// never supplied by the caller.</summary>
internal sealed class AddAdjustmentItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<AddAdjustmentItemCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddAdjustmentItemCommand command, CancellationToken ct = default)
    {
        StockAdjustment? adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == command.AdjustmentId, ct);
        if (adjustment is null)
        {
            return Result.Failure<Guid>(AdjustmentErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, adjustment.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (adjustment.Status != AdjustmentStatus.Draft)
        {
            return Result.Failure<Guid>(AdjustmentErrors.NotDraft);
        }

        if (!await db.Products.AnyAsync(p => p.Id == command.ProductId, ct))
        {
            return Result.Failure<Guid>(AdjustmentErrors.ProductNotFound);
        }

        if (!await db.ProductBatches.AnyAsync(b => b.Id == command.BatchId && b.ProductId == command.ProductId, ct))
        {
            return Result.Failure<Guid>(AdjustmentErrors.BatchNotFound);
        }

        // INV-FIX-1/B5: a second line for the same (product, batch) on this adjustment would
        // apply the same delta twice at confirm.
        bool duplicate = await db.StockAdjustmentItems.AnyAsync(
            i => i.AdjustmentId == adjustment.Id && i.ProductId == command.ProductId && i.BatchId == command.BatchId, ct);
        if (duplicate)
        {
            return Result.Failure<Guid>(AdjustmentErrors.DuplicateLine(command.ProductId, command.BatchId));
        }

        decimal systemQuantity = await db.Stock
            .Where(s => s.ProductId == command.ProductId && s.WarehouseId == adjustment.WarehouseId && s.BatchId == command.BatchId)
            .Select(s => s.Quantity)
            .FirstOrDefaultAsync(ct);

        var item = StockAdjustmentItem.Create(adjustment.Id, command.ProductId, command.BatchId, systemQuantity, command.CountedQuantity);
        db.StockAdjustmentItems.Add(item);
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
internal sealed class RemoveAdjustmentItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<RemoveAdjustmentItemCommand>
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

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, adjustment.WarehouseId, ct);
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
