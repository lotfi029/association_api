using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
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
/// Confirmed.
/// <para>
/// <b>INV-FIX-3/B6/D3:</b> <see cref="StockReceived"/> is now enqueued once per confirmed receipt
/// (not once per line - N6's own recorded gap, closed here), via <c>db.Outbox().Enqueue</c> in
/// this same transaction. Still no consumer exists for it (<c>OutboxProcessor</c> treats zero
/// registered consumers as a successful no-op by design, H16's own precedent) - this is a real,
/// visible row in <c>shared.outbox_messages</c> either way, not a dormant call.
/// </para>
/// </summary>
internal sealed class ConfirmStockReceiptHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, Suppliers.Contracts.ISupplierDirectory suppliers)
    : ICommandHandler<ConfirmStockReceiptCommand>
{
    public async Task<Result> HandleAsync(ConfirmStockReceiptCommand command, CancellationToken ct = default)
    {
        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (receipt is null)
        {
            return Result.Failure(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, receipt.WarehouseId, InventoryPermissions.Receipts.Confirm, ct);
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

        // FIX-1 (A7): a linked receipt still has to match its PO at confirm - same warehouse and supplier, and the PO
        // still Sent or PartiallyReceived (the same comparison as CreateStockReceipt).
        if (receipt.PurchaseOrderId is { } linkedPurchaseOrderId)
        {
            bool matches = await db.PurchaseOrders.AnyAsync(p =>
                p.Id == linkedPurchaseOrderId && p.WarehouseId == receipt.WarehouseId && p.SupplierId == receipt.SupplierId
                && (p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived), ct);
            if (!matches)
            {
                return Result.Failure(ReceivingErrors.PurchaseOrderMismatch);
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        // LR-FIX-1 (D7): the product rows FOR SHARE (the «قابل للإعارة» toggle takes FOR UPDATE), then every lendable line is
        // re-checked here - a line added before the flag was turned on may be fractional or carry the wrong serial count.
        await Infrastructure.Lendings.LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct);

        foreach (StockReceiptItem item in items)
        {
            Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == item.ProductId, ct);
            if (product is null)
            {
                return Result.Failure(ReceivingErrors.ProductNotFound);
            }

            Result lendableLine = LendableReceiptLines.Check(product, item.Quantity, item.SerialNumbers);
            if (lendableLine.IsFailure)
            {
                return lendableLine;
            }

            ProductBatch batch;
            if (product.IsBatchTracked)
            {
                Result<ProductBatch> matched = await GetOrCreateReceivedBatchAsync(db, item, receipt, product, ct);
                if (matched.IsFailure)
                {
                    return Result.Failure(matched.Error);
                }

                batch = matched.Value!;
            }
            else
            {
                batch = await BatchResolver.GetOrCreateImplicitBatchAsync(db, item.ProductId, receipt.SupplierId, item.UnitValue, ct);
            }

            await StockEngine.IncrementAsync(db, item.ProductId, receipt.WarehouseId, batch.Id, item.Quantity, ct);

            StockTransactionWriter.Record(
                db, item.ProductId, receipt.WarehouseId, batch.Id, item.Quantity, StockTransactionType.Receipt,
                now, nameof(StockReceipt), receipt.Id, employeeId);

            // LR (plan §4.1, §8): a lendable line becomes that many units, attributed to the batch's donor, with a Received
            // event each. Lendable stock lives in main warehouses only (D11).
            if (product.IsLendable)
            {
                Result created = await CreateUnitsAsync(item, batch, receipt, employeeId, now, ct);
                if (created.IsFailure)
                {
                    return created;
                }
            }
        }

        Result confirmResult = receipt.Confirm(employeeId);
        if (confirmResult.IsFailure)
        {
            return confirmResult.Error;
        }


        // INV-FIX-3/B6/D3: one event per confirmed receipt, in the same transaction that confirms
        // it - post-commit delivery is the outbox's own job (DomainEventDispatchDecorator), not
        // this handler's.
        db.Outbox().Enqueue(new StockReceived(Guid.CreateVersion7(), timeProvider.GetUtcNow(), receipt.Id, receipt.WarehouseId, receipt.SupplierId, receipt.ContributionKindId));

        // KS-A2 (P9): a receipt against a purchase order counts towards it, in this same transaction,
        // and the PO's progress is published (the kitchen's top-up reacts to a full receipt - SE-A2).
        if (await Features.Purchasing.PurchaseOrderReceiving.ApplyAsync(db, receipt, items, +1, ct) is { } purchaseOrder)
        {
            await Features.Purchasing.PurchaseOrderReceiving.PublishReceivedAsync(db, purchaseOrder, timeProvider.GetUtcNow(), ct);
        }

        // Finance F6 (O5): a vendor receipt raises VendorReceiptConfirmed in this same save - Finance records a Draft expense.
        await VendorReceiptEvents.ConfirmedAsync(db, suppliers, receipt, items, timeProvider.GetUtcNow(), ct);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<Result> CreateUnitsAsync(
        StockReceiptItem item, ProductBatch batch, StockReceipt receipt, Guid employeeId, DateTime now, CancellationToken ct)
    {
        if (await db.Warehouses.AnyAsync(w => w.Id == receipt.WarehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure(LendingErrors.NotMainWarehouse);
        }

        int count = (int)item.Quantity;
        for (int i = 0; i < count; i++)
        {
            string? serial = item.SerialNumbers is { Count: > 0 } serials && i < serials.Count ? serials[i] : null;

            string number = await Infrastructure.Lendings.LendableUnitWriter.NextUnitNumberAsync(db, ct);
            Result<Domain.Lending.LendableUnit> unit = Domain.Lending.LendableUnit.Create(
                number, item.ProductId, batch.Id, batch.SupplierId, receipt.WarehouseId, serial, Domain.Lending.UnitCondition.New,
                receipt.ReceiptDate, item.UnitValue ?? batch.UnitValue, receipt.Id, null);
            if (unit.IsFailure)
            {
                return Result.Failure(unit.Error);
            }

            Result<Domain.Lending.LendableUnit> added = await Infrastructure.Lendings.LendableUnitWriter.CreateAsync(
                db, unit.Value!, new Infrastructure.Lendings.UnitEventContext(
                    Domain.Lending.UnitEventType.Received, now, employeeId, DocumentType: "Receipt", DocumentId: receipt.Id,
                    DocumentNumber: receipt.ReceiptNumber),
                ct);
            if (added.IsFailure)
            {
                return Result.Failure(added.Error);
            }
        }

        return Result.Success();
    }

    /// <summary>FR-RCV-005: "created or matched" - matched by <c>(ProductId, BatchNumber)</c>
    /// among active batches (the table's own unique index), never by also comparing
    /// <c>ExpiryDate</c>. <b>INV-FIX-2/C5(e):</b> a match is only ever accepted silently when this
    /// line's own <see cref="StockReceiptItem.ExpiryDate"/>/<see cref="StockReceiptItem.UnitValue"/>
    /// agree with the existing batch's, where both sides actually have a value - a null on
    /// either side inherits the batch's, never overwrites it (a caller who didn't bother typing
    /// the expiry/value again isn't asserting a different one). A genuinely DIFFERENT non-null
    /// value on either field is rejected with <see cref="Batch.AttributesConflict"/> rather than
    /// silently dropped, the previous (undocumented) behavior.
    /// <para>
    /// <b>INV-FIX-7/R6:</b> a shelf-life-derived expiry (<c>ReceiptDate + ShelfLifeDays</c>) is
    /// computed HERE, and only when creating a brand NEW batch - never stored on the line itself
    /// (see <see cref="StockReceiptItems.AddStockReceiptItemHandler"/>'s own doc comment). Before
    /// this fix, the derivation ran on every line add/update, so receiving the SAME batch number a
    /// second time (a real, common case - a second delivery under one lot number) produced a
    /// freshly re-derived expiry from the SECOND receipt's own date, which then conflicted with the
    /// first receipt's real expiry above and failed with a false <see cref="Batch.AttributesConflict"/>
    /// even though the caller asserted nothing.
    /// </para>
    /// </summary>
    private static async Task<Result<ProductBatch>> GetOrCreateReceivedBatchAsync(
        InventoryDbContext db, StockReceiptItem item, StockReceipt receipt, Product product, CancellationToken ct)
    {
        ProductBatch? existing = await db.ProductBatches
            .FirstOrDefaultAsync(b => b.ProductId == item.ProductId && b.BatchNumber == item.BatchNumber && b.IsActive, ct);

        if (existing is not null)
        {
            bool expiryConflicts = item.ExpiryDate is { } expiry && existing.ExpiryDate is { } existingExpiry && expiry != existingExpiry;
            bool unitValueConflicts = item.UnitValue is { } unitValue && existing.UnitValue is { } existingUnitValue && unitValue != existingUnitValue;

            // INV-FIX-7/R12: a tracked batch's own SupplierId is set once, from the FIRST receipt
            // that created it, and never inherited-if-null the way Expiry/UnitValue are (a real
            // receipt always names a real supplier - StockReceipt.SupplierId is a required Guid,
            // never null on this path) - so a genuinely different supplier receiving the identical
            // batch number is always a real conflict, never a caller who "didn't bother retyping
            // it". Before this check, supplier B receiving a batch number supplier A already held
            // was silently credited to supplier A's own existing batch.
            bool supplierConflicts = existing.SupplierId != receipt.SupplierId;

            if (expiryConflicts || unitValueConflicts || supplierConflicts)
            {
                return Result.Failure<ProductBatch>(BatchErrors.AttributesConflict);
            }

            return Result.Success(existing);
        }

        DateOnly? expiryDate = item.ExpiryDate ?? (product.ShelfLifeDays is { } days ? receipt.ReceiptDate.AddDays(days) : null);
        Result<ProductBatch> batchResult = ProductBatch.Create(
            item.ProductId, item.BatchNumber!, expiryDate, productionDate: null, receipt.SupplierId, receipt.Id, item.UnitValue);
        if (batchResult.IsFailure)
        {
            return batchResult.Error;
        }

        ProductBatch batch = batchResult.Value!;

        db.ProductBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        return Result.Success(batch);
    }
}
