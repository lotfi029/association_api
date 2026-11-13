using BuildingBlocks;
using BuildingBlocks.Outbox;
using Inventory.Application.Features.Purchasing;
using Inventory.Contracts.Events;
using Inventory.Domain;
using Inventory.Domain.Attachments;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Products;
using Inventory.Domain.StockEntries;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Inventory.Infrastructure.Settings;
using Kitchen.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.StockEntries;

/// <summary>
/// INV2 plan §2.4: what submit does, per purpose, in the caller's one transaction. Ported (behaviour, not file shape) from
/// ConfirmStockReceipt (+ GetOrCreateReceivedBatchAsync), ConfirmDistribution (+ DistributionReallocator), ConfirmKitchenIssue,
/// ConfirmReturn (ToSupplier) and the old adjustment's decrement; the fix ids sit beside each rule (checklist
/// <c>docs/INV2-GATES.md</c>). Every gate is re-checked here fresh, never trusted from the draft (H9/C11); every movement
/// goes through <see cref="StockEngine"/> and <see cref="StockTransactionWriter"/> with <c>SourceDocumentType</c>
/// "StockEntry" (D10: the TransactionType keeps the old value the purpose stands for).
/// </summary>
internal static class StockEntrySubmitter
{
    public const string SourceDocumentType = StockEntryLedger.SourceDocumentType; // review S5 R-9: one constant

    public static async Task<Result> SubmitAsync(StockEntryServices s, StockEntry entry, List<StockEntryItem> items, CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return Result.Failure(StockEntryErrors.NoItems);
        }

        Result header = await StockEntryRules.CheckHeaderAsync(s, entry.Header(), ct, atSubmit: true);
        if (header.IsFailure)
        {
            return header;
        }

        // RVF: no stock moves into or out of an inactive warehouse (every purpose, not only family / kitchen issues).
        Result active = await WarehouseActiveRule.EnsureActiveAsync(s.Db, [entry.SourceWarehouseId, entry.TargetWarehouseId], ct);
        if (active.IsFailure)
        {
            return active;
        }

        // Review S2a P-2/D-1: the product rows FOR SHARE BEFORE any line rule reads IsLendable / IsBatchTracked, and every
        // product already tracked is reloaded, so a «قابل للإعارة» toggle committed in between is seen (LR-FIX-1, D7).
        List<Guid> productIds = [.. items.Select(i => i.ProductId).Distinct()];
        await LendableStockGap.AnyLendableAsync(s.Db, productIds, ct);
        foreach (Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<Product> tracked in s.Db.ChangeTracker.Entries<Product>()
                     .Where(e => productIds.Contains(e.Entity.Id)).ToList())
        {
            await tracked.ReloadAsync(ct);
        }

        Result lines = await StockEntryRules.CheckLinesAsync(s, entry, items, ct, checkOverridePermission: false);
        if (lines.IsFailure)
        {
            return lines;
        }

        DateTime now = s.Time.GetUtcNow().UtcDateTime;
        Result moved = entry.Purpose switch
        {
            StockEntryPurpose.Donation or StockEntryPurpose.Purchase => await ReceiveIntoStockAsync(s, entry, items, now, ct),
            StockEntryPurpose.Family or StockEntryPurpose.Kitchen or StockEntryPurpose.SupplierReturn
                or StockEntryPurpose.InternalUse or StockEntryPurpose.Loss => await IssueAsync(s, entry, items, now, ct),
            StockEntryPurpose.FamilyReturn => await StockEntryMovements.FamilyReturnAsync(s, entry, items, now, ct),
            // A transfer moves its own status (Submitted, or InTransit when the target needs receiving - D2).
            StockEntryPurpose.Transfer => await StockEntryMovements.TransferAsync(s, entry, items, now, ct),
            _ => Result.Failure(StockEntryErrors.PurposeMismatch),
        };
        if (moved.IsFailure)
        {
            return moved;
        }

        return entry.IsTransfer ? Result.Success() : entry.Submit(s.EmployeeId, now);
    }

    // ---------------------------------------------------------------- Receipt / Donation, Purchase (ConfirmStockReceipt)
    private static async Task<Result> ReceiveIntoStockAsync(StockEntryServices s, StockEntry entry, List<StockEntryItem> items, DateTime now, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        Guid warehouseId = entry.TargetWarehouseId!.Value;
        Guid supplierId = entry.SupplierId!.Value;
        Guid employeeId = s.EmployeeId;

        // Old confirm: the kind exists and routes to inventory (D8: the seeded Goods kind, stamped at create).
        if (entry.ContributionKindId is not { } kindId
            || !await db.ContributionKinds.AnyAsync(k => k.Id == kindId && k.RoutesToInventory, ct))
        {
            return Result.Failure(StockEntryErrors.ContributionKindMissing);
        }

        // LR-FIX-1 (D7): the product rows FOR SHARE (the «قابل للإعارة» toggle takes FOR UPDATE); lines re-checked above.
        await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct);

        Dictionary<Guid, Product> products = await db.Products.Where(p => items.Select(i => i.ProductId).Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        foreach (StockEntryItem item in items.OrderBy(i => i.LineNo).ToList())
        {
            Product product = products[item.ProductId];
            Result<ProductBatch> batchResult = product.IsBatchTracked
                ? await GetOrCreateReceivedBatchAsync(db, entry, item, product, supplierId, ct)
                : Result.Success(await BatchResolver.GetOrCreateImplicitBatchAsync(db, item.ProductId, supplierId, item.UnitValue, item.UnitOfMeasureId!.Value, ct));
            if (batchResult.IsFailure)
            {
                return Result.Failure(batchResult.Error);
            }

            ProductBatch batch = batchResult.Value!;
            item.AssignBatch(batch.Id);
            // UOM: an item with no default unit takes the unit of its first receipt.
            product.SetDefaultUnitIfMissing(item.UnitOfMeasureId!.Value);

            await StockEngine.IncrementAsync(db, item.ProductId, warehouseId, batch.Id, item.Quantity, ct);
            StockTransactionWriter.Record(
                db, item.ProductId, warehouseId, batch.Id, item.Quantity, StockTransactionType.Receipt, now, SourceDocumentType, entry.Id, employeeId);

            // LR (plan §4.1, §8): a lendable line becomes that many units, attributed to the batch's donor.
            if (product.IsLendable)
            {
                Result units = await CreateUnitsAsync(db, entry, item, batch, warehouseId, employeeId, now, ct);
                if (units.IsFailure)
                {
                    return units;
                }
            }
        }

        // INV-FIX-3/B6/D3: one StockReceived per submitted receipt (P1: ReceiptId = the entry id).
        db.Outbox().Enqueue(new StockReceived(Guid.CreateVersion7(), s.Time.GetUtcNow(), entry.Id, warehouseId, supplierId, kindId));

        // KS-A2 (P9): PO progress, published (the kitchen top-up reacts to a full receipt - SE-A2).
        if (await PurchaseOrderReceiving.ApplyAsync(db, entry.PurchaseOrderId, items.Select(i => (i.ProductId, i.Quantity)), +1, ct) is { } order)
        {
            await PurchaseOrderReceiving.PublishReceivedAsync(db, order, s.Time.GetUtcNow(), ct);
        }

        // Finance F6 (O5): a vendor receipt (= Purpose Purchase) raises VendorReceiptConfirmed in this same save.
        await VendorReceiptEvents.ConfirmedAsync(
            db, s.Suppliers, entry.Id, entry.Number, entry.PostingDate, supplierId, warehouseId, entry.PurchaseOrderId, entry.SeasonId,
            [.. items.Select(i => (i.Quantity, i.UnitValue))], s.Time.GetUtcNow(), ct);
        return Result.Success();
    }

    /// <summary>FR-RCV-005 "created or matched" + INV-FIX-2/C5(e), INV-FIX-7/R6/R12 (from ConfirmStockReceipt): a match by
    /// (product, number) among active batches accepts only agreeing expiry/value/supplier; a new batch takes its expiry from
    /// the line, else the posting date + shelf life. §2.5: a blank number is generated <c>B-&lt;yyMMdd&gt;-&lt;entry
    /// digits&gt;-&lt;line&gt;</c> (always a new batch).</summary>
    private static async Task<Result<ProductBatch>> GetOrCreateReceivedBatchAsync(
        InventoryDbContext db, StockEntry entry, StockEntryItem item, Product product, Guid supplierId, CancellationToken ct)
    {
        string number = item.BatchNumber
            // RVF: the number's letters too (IN… vs a migrated RCV…), so a generated number never matches an old receipt's batch.
            ?? $"B-{entry.PostingDate:yyMMdd}-{new string([.. entry.Number.Where(char.IsLetterOrDigit)])}-{item.LineNo}";
        ProductBatch? existing = await db.ProductBatches.FirstOrDefaultAsync(b => b.ProductId == item.ProductId && b.BatchNumber == number && b.IsActive, ct);
        if (existing is not null)
        {
            bool expiryConflicts = item.ExpiryDate is { } expiry && existing.ExpiryDate is { } existingExpiry && expiry != existingExpiry;
            bool valueConflicts = item.UnitValue is { } value && existing.UnitValue is { } existingValue && value != existingValue;
            bool supplierConflicts = existing.SupplierId != supplierId;
            // UOM: a batch's quantities are in one unit.
            bool unitConflicts = existing.UnitOfMeasureId != item.UnitOfMeasureId;
            return expiryConflicts || valueConflicts || supplierConflicts || unitConflicts
                ? Result.Failure<ProductBatch>(BatchErrors.AttributesConflict)
                : Result.Success(existing);
        }

        DateOnly? expiryDate = item.ExpiryDate ?? (product.ShelfLifeDays is { } days ? entry.PostingDate.AddDays(days) : null);
        Result<ProductBatch> created = ProductBatch.Create(item.ProductId, number, expiryDate, productionDate: null, supplierId, sourceReceiptId: null, item.UnitValue, item.UnitOfMeasureId!.Value);
        if (created.IsFailure)
        {
            return created;
        }

        ProductBatch batch = created.Value!;
        batch.LinkSourceEntry(entry.Id);
        db.ProductBatches.Add(batch);
        await db.SaveChangesAsync(ct);
        return Result.Success(batch);
    }

    /// <summary>LR (ConfirmStockReceipt.CreateUnitsAsync): one unit per quantity, main warehouses only, a Received event each.</summary>
    private static async Task<Result> CreateUnitsAsync(
        InventoryDbContext db, StockEntry entry, StockEntryItem item, ProductBatch batch, Guid warehouseId, Guid employeeId, DateTime now, CancellationToken ct)
    {
        if (await db.Warehouses.AnyAsync(w => w.Id == warehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure(LendingErrors.NotMainWarehouse);
        }

        int count = (int)item.Quantity;
        for (int i = 0; i < count; i++)
        {
            string? serial = item.SerialNumbers is { Count: > 0 } serials && i < serials.Count ? serials[i] : null;
            string number = await LendableUnitWriter.NextUnitNumberAsync(db, ct);
            Result<LendableUnit> unit = LendableUnit.Create(
                number, item.ProductId, batch.Id, batch.SupplierId, warehouseId, serial, UnitCondition.New, entry.PostingDate,
                item.UnitValue ?? batch.UnitValue, sourceReceiptId: null, null);
            if (unit.IsFailure)
            {
                return Result.Failure(unit.Error);
            }

            unit.Value!.LinkSourceEntry(entry.Id);
            Result<LendableUnit> added = await LendableUnitWriter.CreateAsync(
                db, unit.Value!, new UnitEventContext(UnitEventType.Received, now, employeeId, DocumentType: SourceDocumentType, DocumentId: entry.Id, DocumentNumber: entry.Number),
                ct);
            if (added.IsFailure)
            {
                return Result.Failure(added.Error);
            }
        }

        return Result.Success();
    }

    // ---------------------------------------------------------------- Issue (ConfirmDistribution / ConfirmKitchenIssue / ConfirmReturn ToSupplier / adjustment)
    private static async Task<Result> IssueAsync(StockEntryServices s, StockEntry entry, List<StockEntryItem> items, DateTime now, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        Guid warehouseId = entry.SourceWarehouseId!.Value;
        DateOnly today = OrganizationCalendar.Today(s.Time);

        // LR-FIX-1 (D12): a line added before the product became lendable is refused here (FOR SHARE on the products).
        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        if (entry.Purpose is StockEntryPurpose.Family or StockEntryPurpose.Kitchen)
        {
            // Distribution #2/#3, KitchenIssue #2/#3: every product and the warehouse active.
            Guid[] productIds = [.. items.Select(i => i.ProductId).Distinct()];
            if (await db.Products.CountAsync(p => productIds.Contains(p.Id) && p.IsActive, ct) != productIds.Length)
            {
                return Result.Failure(StockEntryErrors.ProductInactive);
            }

            Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, ct);
            if (warehouse is null || !warehouse.IsActive)
            {
                return Result.Failure(StockEntryErrors.WarehouseInactive);
            }
        }

        if (entry.Purpose == StockEntryPurpose.Family)
        {
            // Distribution #7: not in the future; #8: proof where the setting asks for one.
            if (entry.PostingDate > today)
            {
                return Result.Failure(StockEntryErrors.DateInFuture);
            }

            bool requireProof = await InventorySettingsReader.GetBoolAsync(db, SettingKeys.RequireDistributionProof, false, ct);
            if (requireProof && !await db.Attachments.AnyAsync(a =>
                    a.OwnerType == AttachmentOwnerType.StockEntry && a.OwnerId == entry.Id && a.Kind == AttachmentKind.Proof && a.IsActive, ct))
            {
                return Result.Failure(StockEntryErrors.ProofRequired);
            }
        }

        // INV-FIX-7/R2 shape: FEFO re-run against CURRENT stock; the draft's batches are advisory (overrides kept).
        DateOnly asOf = StockEntryAllocation.AsOf(entry, today);
        Result allocated = await StockEntryAllocation.AllocateAsync(db, s.Warehouses, entry, items, asOf, ct);
        if (allocated.IsFailure)
        {
            return allocated;
        }

        // Distribution/KitchenIssue #4/#5: per (product, batch), the batch exists, is not expired as of the cut-off (a Loss may
        // write off an expired batch) and holds the summed request.
        foreach (IGrouping<(Guid ProductId, Guid BatchId), StockEntryItem> group in items.GroupBy(i => (i.ProductId, i.BatchId!.Value)))
        {
            ProductBatch? batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == group.Key.BatchId, ct);
            if (batch is null)
            {
                return Result.Failure(StockEntryErrors.BatchNotFound);
            }

            if (entry.Purpose is StockEntryPurpose.Family or StockEntryPurpose.Kitchen && batch.ExpiryDate is { } expiry && expiry < asOf)
            {
                return Result.Failure(StockEntryErrors.BatchExpired);
            }
        }

        StockTransactionType type = entry.Purpose switch
        {
            StockEntryPurpose.Family => StockTransactionType.Distribution,
            StockEntryPurpose.Kitchen => StockTransactionType.KitchenIssue,
            StockEntryPurpose.SupplierReturn => StockTransactionType.Return,
            _ => StockTransactionType.Adjustment,
        };

        List<MaterialsIssuedToKitchenLine> kitchenLines = [];
        // Review S2a D-7: one global order (product, batch) for the stock rows, so two issues over the same batches never
        // wait on each other in reverse order.
        foreach (StockEntryItem item in items.OrderBy(i => i.ProductId).ThenBy(i => i.BatchId))
        {
            Guid batchId = item.BatchId!.Value;
            if (!await StockEngine.TryDecrementAsync(db, item.ProductId, warehouseId, batchId, item.Quantity, ct))
            {
                return Result.Failure(StockEntryErrors.InsufficientStock);
            }

            StockTransactionWriter.Record(db, item.ProductId, warehouseId, batchId, -item.Quantity, type, now, SourceDocumentType, entry.Id, s.EmployeeId);

            if (entry.Purpose == StockEntryPurpose.Kitchen)
            {
                ProductBatch? batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == batchId, ct);
                kitchenLines.Add(new MaterialsIssuedToKitchenLine(item.ProductId, batchId, batch?.BatchNumber, batch?.ExpiryDate, batch?.UnitValue, item.Quantity));
            }
        }

        // K5: MaterialsIssuedToKitchen, payload unchanged (P1: IssueId/Number = the entry's).
        if (entry.Purpose == StockEntryPurpose.Kitchen)
        {
            db.Outbox().Enqueue(new MaterialsIssuedToKitchen(
                Guid.CreateVersion7(), s.Time.GetUtcNow(), entry.Id, entry.Number, entry.KitchenId!.Value, warehouseId, entry.KitchenRequestId, kitchenLines));
        }

        return Result.Success();
    }
}
