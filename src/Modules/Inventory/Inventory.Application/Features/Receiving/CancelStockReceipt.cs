using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Receiving;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Receiving;

internal sealed class CancelStockReceiptValidator : AbstractValidator<CancelStockReceiptCommand>
{
    public CancelStockReceiptValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>Inventory.Receipts.Cancel. A Draft is cancelled with no stock or PO movement (FIX-4, M1). A Confirmed one, FR-RCV-006: only where the full received quantity of
/// every line this receipt created is still present in the warehouse - checked against
/// <see cref="StockTransaction"/>, not <see cref="StockReceiptItem"/>, since the transaction rows
/// are the exact <c>(ProductId, WarehouseId, BatchId, Quantity)</c> truth of what confirmation
/// actually applied. Writes reversing transactions (<see cref="StockTransactionWriter.Reverse"/>);
/// never edits or deletes the originals (BR-INV-017/FR-TRX-003).</summary>
internal sealed class CancelStockReceiptHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, Suppliers.Contracts.ISupplierDirectory suppliers)
    : ICommandHandler<CancelStockReceiptCommand>
{
    public async Task<Result> HandleAsync(CancelStockReceiptCommand command, CancellationToken ct = default)
    {
        StockReceipt? receipt = await db.StockReceipts.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (receipt is null)
        {
            return Result.Failure(ReceivingErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, receipt.WarehouseId, InventoryPermissions.Receipts.Cancel, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        // FIX-4 (M1): a Draft moved no stock and counted nothing on its PO - cancelling it is a status change only.
        if (receipt.Status == ReceiptStatus.Draft)
        {
            Result cancelResult2 = receipt.Cancel(Guid.Parse(currentUser.UserId!), command.Reason);
            if (cancelResult2.IsFailure)
            {
                return cancelResult2.Error;
            }

            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        if (receipt.Status != ReceiptStatus.Confirmed)
        {
            return Result.Failure(ReceivingErrors.NotConfirmed);
        }

        // FIX-1 (R1): a PO closed short already raised the kitchen's top-up from what arrived - its receipts stay.
        if (receipt.PurchaseOrderId is { } linkedPurchaseOrderId
            && await db.PurchaseOrders.AnyAsync(p => p.Id == linkedPurchaseOrderId && p.Status == PurchaseOrderStatus.ClosedShort, ct))
        {
            return Result.Failure(PurchaseOrderErrors.ClosedShortLocked);
        }

        List<StockTransaction> original = await db.StockTransactions
            .Where(t => t.SourceDocumentType == nameof(StockReceipt) && t.SourceDocumentId == receipt.Id && t.TransactionType == StockTransactionType.Receipt)
            .ToListAsync(ct);

        foreach (StockTransaction transaction in original)
        {
            decimal available = await db.Stock
                .Where(s => s.ProductId == transaction.ProductId && s.WarehouseId == transaction.WarehouseId && s.BatchId == transaction.BatchId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            if (available < transaction.Quantity)
            {
                return Result.Failure(ReceivingErrors.AlreadyMovedOn);
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        // LR (owner review R4): the units this receipt created never existed - they become Voided (terminal, excluded from
        // every list, report and count), never Retired. Only while every one is untouched: Available, in the receipt's
        // warehouse, never lent.
        List<Domain.Lending.LendableUnit> units = await db.LendableUnits.AsNoTracking()
            .Where(u => u.SourceReceiptId == receipt.Id && u.Status != Domain.Lending.LendableUnitStatus.Voided).ToListAsync(ct);
        if (units.Any(u => u.Status != Domain.Lending.LendableUnitStatus.Available || u.TimesLent > 0 || u.WarehouseId != receipt.WarehouseId))
        {
            return Result.Failure(LendableUnitErrors.ReceiptUnitsInUse);
        }

        // LR-FIX-1 (D7): a lendable product's stock may never fall below its counted units. Units registered from this
        // receipt's stock after it was confirmed (or by turning the flag on) are not voided here, so they must still fit.
        // LR-FIX-2: the product rows FOR SHARE (no toggle meanwhile), each stock row FOR UPDATE (no registration meanwhile),
        // and one check per (product, warehouse, batch) over the summed lines - two lines on one batch move it twice.
        Guid[] productIds = [.. original.Select(t => t.ProductId).Distinct()];
        await Infrastructure.Lendings.LendableStockGap.AnyLendableAsync(db, productIds, ct);
        HashSet<Guid> lendable = [.. await db.Products.Where(p => productIds.Contains(p.Id) && p.IsLendable).Select(p => p.Id).ToListAsync(ct)];
        foreach (IGrouping<(Guid ProductId, Guid WarehouseId, Guid BatchId), StockTransaction> group in original.Where(t => lendable.Contains(t.ProductId)).GroupBy(t => (t.ProductId, t.WarehouseId, t.BatchId)))
        {
            (Guid productId, Guid warehouseId, Guid batchId) = group.Key;
            List<decimal> locked = await db.Database.SqlQuery<decimal>($"""
                SELECT "Quantity" AS "Value" FROM inv."Stock"
                WHERE "ProductId" = {productId} AND "WarehouseId" = {warehouseId} AND "BatchId" = {batchId}
                FOR UPDATE
                """).ToListAsync(ct);
            decimal stock = locked.Count == 0 ? 0 : locked[0];
            int counted = await Infrastructure.Lendings.UnitReads.CountedInStock(db.LendableUnits).CountAsync(
                u => u.ProductId == productId && u.WarehouseId == warehouseId && u.BatchId == batchId, ct);
            int voidedHere = units.Count(u => u.ProductId == productId && u.WarehouseId == warehouseId && u.BatchId == batchId);
            if (stock - group.Sum(t => t.Quantity) < counted - voidedHere)
            {
                return Result.Failure(LendableUnitErrors.ReceiptUnitsInUse);
            }
        }

        foreach (Domain.Lending.LendableUnit unit in units)
        {
            Result<Infrastructure.Lendings.UnitSnapshot> voided = await Infrastructure.Lendings.LendableUnitWriter.ChangeAsync(
                db, unit.Id, Domain.Lending.LendableUnitStatus.Available,
                new Infrastructure.Lendings.UnitChange(Domain.Lending.LendableUnitStatus.Voided, SetWarehouse: true, WarehouseId: null),
                new Infrastructure.Lendings.UnitEventContext(
                    Domain.Lending.UnitEventType.Voided, now, employeeId, "إلغاء إيصال الاستلام", DocumentType: "Receipt",
                    DocumentId: receipt.Id, DocumentNumber: receipt.ReceiptNumber),
                ct);
            if (voided.IsFailure)
            {
                return Result.Failure(voided.Error);
            }
        }

        foreach (StockTransaction transaction in original)
        {
            bool decremented = await StockEngine.TryDecrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, transaction.Quantity, ct);
            if (!decremented)
            {
                // Backstop: the pre-check above passed but a concurrent movement landed between it
                // and this decrement - fail closed rather than reverse only part of the receipt.
                return Result.Failure(ReceivingErrors.AlreadyMovedOn);
            }

            StockTransactionWriter.Reverse(db, transaction, now, employeeId);
        }

        // KS-A2 (P9): a cancelled receipt no longer counts towards its purchase order.
        List<StockReceiptItem> receiptItems = await db.StockReceiptItems.Where(i => i.ReceiptId == receipt.Id).ToListAsync(ct);
        if (await Features.Purchasing.PurchaseOrderReceiving.ApplyAsync(db, receipt, receiptItems, -1, ct) is { } purchaseOrder)
        {
            // FIX-1 (C4): the PO went back from Received / PartiallyReceived - the kitchen refreshes readiness.
            await Features.Purchasing.PurchaseOrderReceiving.PublishReceivedAsync(db, purchaseOrder, timeProvider.GetUtcNow(), ct);
        }

        Result cancelResult = receipt.Cancel(employeeId, command.Reason);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }


        // Finance F6 (O5, N5): the one path that changes a Confirmed receipt - a vendor receipt raises VendorReceiptCancelled.
        await VendorReceiptEvents.CancelledAsync(db, suppliers, receipt, command.Reason, timeProvider.GetUtcNow(), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
