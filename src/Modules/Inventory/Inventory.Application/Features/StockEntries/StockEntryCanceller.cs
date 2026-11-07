using BuildingBlocks;
using Inventory.Application.Features.Purchasing;
using Inventory.Application.Features.Receiving;
using Inventory.Contracts;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Stock;
using Inventory.Domain.StockEntries;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.StockEntries;

/// <summary>
/// INV2 §2.3: cancelling a Submitted or InTransit entry reverses exactly the ledger rows its submit wrote, never edits them
/// (FR-TRX-003). Ported from CancelStockReceipt, CancelDistribution, CancelReturn and CancelTransfer (docs/INV2-GATES.md):
/// <list type="bullet">
/// <item>every original row is checked first - a positive row (stock that came in) must still be there, or
///   <c>AlreadyMovedOn</c>; then each is undone (decrement a positive row, increment a negative one) and a Reversal row
///   staged;</item>
/// <item>a receipt: the closed-short PO lock (FIX-1 R1), its lendable units voided while untouched (LR R4, LR-FIX-1/2), the PO
///   back (KS-A2 P9, FIX-1 C4) and VendorReceiptCancelled (Finance F6);</item>
/// <item>a family issue: refused while a return is linked to it (RV3 INV-F1);</item>
/// <item>P4 (old behaviour wins): a kitchen issue, a received transfer, a kitchen return and an automatic transit loss can't be
///   cancelled (the old documents had no such cancel; a transit loss moved nothing).</item>
/// </list>
/// The caller locked the entry row first (<see cref="StockEntryMovements.LockAsync"/>).
/// </summary>
internal static class StockEntryCanceller
{
    public static async Task<Result> CancelAsync(StockEntryServices s, StockEntry entry, string reason, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        // The caller passed the write gate; the reads below stay inside the moved warehouse's view scope.
        Result visible = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(
            db, s.Warehouses, StockEntryAccess.MovedWarehouse(entry.EntryType, entry.SourceWarehouseId, entry.TargetWarehouseId), ct);
        if (visible.IsFailure)
        {
            return visible;
        }

        bool cancellable = entry.Status switch
        {
            StockEntryStatus.InTransit => true,
            StockEntryStatus.Submitted => entry.Purpose is not (StockEntryPurpose.Kitchen or StockEntryPurpose.Transfer or StockEntryPurpose.KitchenReturn)
                && !(entry.Purpose == StockEntryPurpose.Loss && entry.SourceEntryId is not null),
            _ => false,
        };
        if (!cancellable)
        {
            return Result.Failure(StockEntryErrors.NotCancellable);
        }

        bool receipt = entry.Purpose is StockEntryPurpose.Donation or StockEntryPurpose.Purchase;
        if (receipt && entry.PurchaseOrderId is { } poId
            && await db.PurchaseOrders.AnyAsync(p => p.Id == poId && p.Status == PurchaseOrderStatus.ClosedShort, ct))
        {
            return Result.Failure(StockEntryErrors.PurchaseOrderClosedShort);
        }

        if (entry.Purpose == StockEntryPurpose.Family && await db.StockEntries.AnyAsync(r =>
                r.SourceEntryId == entry.Id && r.IsActive && r.Purpose == StockEntryPurpose.FamilyReturn
                && (r.Status == StockEntryStatus.Submitted
                    || r.Status == StockEntryStatus.Draft && db.StockEntryItems.Any(i => i.EntryId == r.Id)), ct))
        {
            return Result.Failure(StockEntryErrors.HasReturns);
        }

        List<StockTransaction> original = await db.StockTransactions
            .Where(t => t.SourceDocumentType == StockEntrySubmitter.SourceDocumentType && t.SourceDocumentId == entry.Id
                && t.TransactionType != StockTransactionType.Reversal && t.ReversalOfTransactionId == null)
            .ToListAsync(ct);

        foreach (IGrouping<(Guid ProductId, Guid WarehouseId, Guid BatchId), StockTransaction> group in original.Where(t => t.Quantity > 0)
                     .GroupBy(t => (t.ProductId, t.WarehouseId, t.BatchId)))
        {
            decimal available = await db.Stock
                .Where(st => st.ProductId == group.Key.ProductId && st.WarehouseId == group.Key.WarehouseId && st.BatchId == group.Key.BatchId)
                .Select(st => st.Quantity).FirstOrDefaultAsync(ct);
            if (available < group.Sum(t => t.Quantity))
            {
                return Result.Failure(StockEntryErrors.AlreadyMovedOn);
            }
        }

        Guid employeeId = s.EmployeeId;
        DateTime now = s.Time.GetUtcNow().UtcDateTime;
        Guid[] productIds = [.. original.Select(t => t.ProductId).Distinct()];
        if (receipt)
        {
            Result units = await VoidReceiptUnitsAsync(db, s.Warehouses, entry, original, productIds, employeeId, now, ct);
            if (units.IsFailure)
            {
                return units;
            }
        }
        else if (await LendableStockGap.AnyLendableAsync(db, productIds, ct))
        {
            // LR-FIX-2 (D7): a reversal moves stock - never of a lendable product.
            return Result.Failure(ProductErrors.IsLendable);
        }

        foreach (StockTransaction transaction in original.OrderBy(t => t.ProductId).ThenBy(t => t.BatchId))
        {
            if (transaction.Quantity > 0)
            {
                // Backstop: a concurrent movement between the pre-check and here - fail closed, never a partial reversal.
                if (!await StockEngine.TryDecrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, transaction.Quantity, ct))
                {
                    return Result.Failure(StockEntryErrors.AlreadyMovedOn);
                }
            }
            else if (transaction.Quantity < 0)
            {
                await StockEngine.IncrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, -transaction.Quantity, ct);
            }

            StockTransactionWriter.Reverse(db, transaction, now, employeeId);
        }

        if (receipt)
        {
            List<StockEntryItem> items = await db.StockEntryItems.Where(i => i.EntryId == entry.Id).ToListAsync(ct);
            if (await PurchaseOrderReceiving.ApplyAsync(db, entry.PurchaseOrderId, items.Select(i => (i.ProductId, i.Quantity)), -1, ct) is { } order)
            {
                await PurchaseOrderReceiving.PublishReceivedAsync(db, order, s.Time.GetUtcNow(), ct);
            }

            await VendorReceiptEvents.CancelledAsync(db, s.Suppliers, entry.Id, entry.Number, entry.SupplierId!.Value, reason, s.Time.GetUtcNow(), ct);
        }

        return entry.Cancel(employeeId, reason, now);
    }

    /// <summary>LR (R4) + LR-FIX-1/2: the units this receipt created become Voided while untouched, and a lendable product's
    /// stock never falls below its counted units.</summary>
    private static async Task<Result> VoidReceiptUnitsAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, StockEntry entry, List<StockTransaction> original, Guid[] productIds, Guid employeeId, DateTime now, CancellationToken ct)
    {
        Guid warehouseId = entry.TargetWarehouseId!.Value;
        Result visible = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, warehouseId, ct);
        if (visible.IsFailure)
        {
            return visible;
        }

        List<LendableUnit> units = await db.LendableUnits.AsNoTracking()
            .Where(u => u.SourceEntryId == entry.Id && u.Status != LendableUnitStatus.Voided).ToListAsync(ct);
        if (units.Any(u => u.Status != LendableUnitStatus.Available || u.TimesLent > 0 || u.WarehouseId != warehouseId))
        {
            return Result.Failure(LendableUnitErrors.ReceiptUnitsInUse);
        }

        await LendableStockGap.AnyLendableAsync(db, productIds, ct);
        HashSet<Guid> lendable = [.. await db.Products.Where(p => productIds.Contains(p.Id) && p.IsLendable).Select(p => p.Id).ToListAsync(ct)];
        foreach (IGrouping<(Guid ProductId, Guid WarehouseId, Guid BatchId), StockTransaction> group in original
                     .Where(t => lendable.Contains(t.ProductId)).GroupBy(t => (t.ProductId, t.WarehouseId, t.BatchId)))
        {
            (Guid productId, Guid groupWarehouse, Guid batchId) = group.Key;
            List<decimal> locked = await db.Database.SqlQuery<decimal>($"""
                SELECT "Quantity" AS "Value" FROM inv."Stock"
                WHERE "ProductId" = {productId} AND "WarehouseId" = {groupWarehouse} AND "BatchId" = {batchId}
                FOR UPDATE
                """).ToListAsync(ct);
            decimal stock = locked.Count == 0 ? 0 : locked[0];
            int counted = await UnitReads.CountedInStock(db.LendableUnits).CountAsync(
                u => u.ProductId == productId && u.WarehouseId == groupWarehouse && u.BatchId == batchId, ct);
            int voidedHere = units.Count(u => u.ProductId == productId && u.WarehouseId == groupWarehouse && u.BatchId == batchId);
            if (stock - group.Sum(t => t.Quantity) < counted - voidedHere)
            {
                return Result.Failure(LendableUnitErrors.ReceiptUnitsInUse);
            }
        }

        foreach (LendableUnit unit in units)
        {
            Result<UnitSnapshot> voided = await LendableUnitWriter.ChangeAsync(
                db, unit.Id, LendableUnitStatus.Available,
                new UnitChange(LendableUnitStatus.Voided, SetWarehouse: true, WarehouseId: null),
                new UnitEventContext(UnitEventType.Voided, now, employeeId, "إلغاء حركة الاستلام", DocumentType: StockEntrySubmitter.SourceDocumentType,
                    DocumentId: entry.Id, DocumentNumber: entry.Number),
                ct);
            if (voided.IsFailure)
            {
                return Result.Failure(voided.Error);
            }
        }

        return Result.Success();
    }
}
