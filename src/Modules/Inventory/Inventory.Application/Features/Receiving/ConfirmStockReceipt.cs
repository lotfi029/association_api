using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Domain.Receiving;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Receiving;

internal sealed class ConfirmStockReceiptValidator : AbstractValidator<ConfirmStockReceiptCommand>
{
    public ConfirmStockReceiptValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Receipts.Confirm. FR-RCV-005: one transaction - batches created or matched,
/// stock incremented, one <see cref="Domain.Stock.StockTransaction"/> per line, header moved to
/// Confirmed. The outbox row for <c>StockReceived</c> is left for N9 (no integration-event
/// consumer exists yet; <c>OutboxProcessor</c> treats zero consumers as a successful no-op by
/// design, matching H16's own precedent, but nothing here enqueues one yet since this session has
/// no event contract to enqueue - recorded as a gap for whichever session first needs it, not
/// silently dropped).</summary>
internal sealed class ConfirmStockReceiptHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ConfirmStockReceiptCommand>
{
    public async Task<Result> HandleAsync(ConfirmStockReceiptCommand command, CancellationToken ct = default)
    {
        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (receipt is null)
        {
            return Result.Failure(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, receipt.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (receipt.Status != ReceiptStatus.Draft)
        {
            return Result.Failure(ReceivingErrors.NotDraft);
        }

        List<StockReceiptItem> items = await db.StockReceiptItems.Where(i => i.ReceiptId == receipt.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(ReceivingErrors.NoItems);
        }

        Domain.Lookups.ContributionKind? kind = await db.ContributionKinds.FirstOrDefaultAsync(k => k.Id == receipt.ContributionKindId, ct);
        if (kind is null)
        {
            return Result.Failure(ReceivingErrors.ContributionKindNotFound);
        }

        if (!kind.RoutesToInventory)
        {
            return Result.Failure(ReceivingErrors.KindDoesNotRouteToInventory);
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (StockReceiptItem item in items)
        {
            Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == item.ProductId, ct);
            if (product is null)
            {
                return Result.Failure(ReceivingErrors.ProductNotFound);
            }

            ProductBatch batch = product.IsBatchTracked
                ? await GetOrCreateReceivedBatchAsync(db, item, receipt, ct)
                : await BatchResolver.GetOrCreateImplicitBatchAsync(db, item.ProductId, ct);

            await StockEngine.IncrementAsync(db, item.ProductId, receipt.WarehouseId, batch.Id, item.Quantity, ct);

            StockTransactionWriter.Record(
                db, item.ProductId, receipt.WarehouseId, batch.Id, item.Quantity, StockTransactionType.Receipt,
                now, nameof(StockReceipt), receipt.Id, employeeId);
        }

        receipt.Confirm(employeeId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>FR-RCV-005: "created or matched" - matched by <c>(ProductId, BatchNumber)</c>
    /// among active batches (the table's own unique index), never by also comparing
    /// <c>ExpiryDate</c>; a matched batch's own fields are left exactly as they were, the same
    /// match-only shape as <see cref="BatchResolver.GetOrCreateImplicitBatchAsync"/>.</summary>
    private static async Task<ProductBatch> GetOrCreateReceivedBatchAsync(
        InventoryDbContext db, StockReceiptItem item, StockReceipt receipt, CancellationToken ct)
    {
        ProductBatch? existing = await db.ProductBatches
            .FirstOrDefaultAsync(b => b.ProductId == item.ProductId && b.BatchNumber == item.BatchNumber && b.IsActive, ct);

        if (existing is not null)
        {
            return existing;
        }

        var batch = ProductBatch.Create(
            item.ProductId, item.BatchNumber!, item.ExpiryDate, productionDate: null, receipt.SupplierId, receipt.Id, item.UnitValue);

        db.ProductBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        return batch;
    }
}
