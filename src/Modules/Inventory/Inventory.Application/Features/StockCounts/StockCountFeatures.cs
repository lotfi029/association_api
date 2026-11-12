using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Application.Features.Products;
using Inventory.Application.Features.StockEntries;
using Inventory.Contracts;
using Inventory.Contracts.StockCounts;
using Inventory.Domain;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Domain.Stock;
using Inventory.Domain.StockCounts;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Inventory.Infrastructure.Settings;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.StockCounts;

// INV2 plan §2.6 / S3: the stock count - ported from the old adjustment (CreateAdjustment, AdjustmentItems, ConfirmAdjustment,
// CancelAdjustment; docs/INV2-GATES.md §5). Every write is G5 with the count permission on the count's warehouse (the old
// adjustment routes admitted Kitchen.Store.Operate on the kitchen side of a kitchen store).

internal static class StockCountRules
{
    public const string SourceDocumentType = "StockCount";

    public static Task<Result> EnsureWarehouseWritableAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, Guid warehouseId, string permission, CancellationToken ct) =>
        WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, warehouseId, permission, ct);

    /// <summary>The snapshot row for a (product, batch): a tracked batch's own stock, or an untracked product's sum over its
    /// implicit batches (INV-FIX-2/C5(b)). Read inside the caller's scope check.</summary>
    /// <summary>UOM: an untracked row sums only the implicit batches of its own unit.</summary>
    public static async Task<decimal> SystemQuantityAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Guid warehouseId, Guid productId, Guid? batchId, Guid unitOfMeasureId, CancellationToken ct) =>
        batchId is { } b
            ? await db.Stock.ApplyWarehouseScope(warehouseContext).Where(s => s.WarehouseId == warehouseId && s.ProductId == productId && s.BatchId == b)
                .SumAsync(s => s.Quantity, ct)
            : await db.Stock.ApplyWarehouseScope(warehouseContext)
                .Where(s => s.WarehouseId == warehouseId && s.ProductId == productId
                    && db.ProductBatches.Any(pb => pb.Id == s.BatchId && pb.BatchNumber == ProductBatch.UntrackedBatchNumber && pb.UnitOfMeasureId == unitOfMeasureId))
                .SumAsync(s => s.Quantity, ct);

    public static async Task LockAsync(InventoryDbContext db, Guid countId, CancellationToken ct) =>
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"StockCounts\" WHERE \"Id\" = {countId} FOR UPDATE").ToListAsync(ct);
}

internal sealed class CreateStockCountValidator : AbstractValidator<CreateStockCountCommand>
{
    public CreateStockCountValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined(r, out CountReason _)).WithMessage("سبب الجرد غير صحيح.");
        // INV-FIX-4/M4: the transit loss is recorded by a transfer receive, never chosen by hand.
        RuleFor(c => c.Reason).Must(r => !EnumInput.TryParseDefined(r, out CountReason reason) || reason != CountReason.TransitLoss)
            .WithMessage("عجز النقل يُسجَّل تلقائيًا عند استلام التحويل.");
        RuleFor(c => c.ReasonText).MaximumLength(500);
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary><c>POST stock-counts</c>: the snapshot (§2.6).</summary>
internal sealed class CreateStockCountHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateStockCountCommand, StockCountCreated>
{
    public async Task<Result<StockCountCreated>> HandleAsync(CreateStockCountCommand command, CancellationToken ct = default)
    {
        Result gate = await StockCountRules.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, InventoryPermissions.StockCounts.Create, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<StockCountCreated>(gate.Error);
        }

        if (command.CountDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure<StockCountCreated>(StockEntryErrors.DateInFuture);
        }

        EnumInput.TryParseDefined(command.Reason, out CountReason reason);
        string number = await DocumentNumbering.NextAsync(db, DocumentNumbering.StockEntrySequences.Count, "CNT", 6, "-", ct);
        Result<StockCount> created = StockCount.Create(
            number, command.WarehouseId, command.CountDate, command.IsOpening, command.IsOpening ? CountReason.Opening : reason, command.ReasonText,
            command.Notes, Guid.Parse(currentUser.UserId!));
        if (created.IsFailure)
        {
            return Result.Failure<StockCountCreated>(created.Error);
        }

        StockCount count = created.Value!;
        db.StockCounts.Add(count);

        // Tracked products per batch; untracked as one row summed across their implicit batches; non-zero only.
        var rows = await db.Stock.ApplyWarehouseScope(warehouseContext)
            .Where(s => s.WarehouseId == command.WarehouseId && s.Quantity != 0)
            .Join(db.ProductBatches, s => s.BatchId, b => b.Id,
                (s, b) => new { s.ProductId, s.BatchId, s.Quantity, b.UnitOfMeasureId, Implicit = b.BatchNumber == ProductBatch.UntrackedBatchNumber })
            // Review S3 C-3: a lendable product is counted by its units, never here.
            .Where(r => db.Products.Any(p => p.Id == r.ProductId && !p.IsLendable))
            .ToListAsync(ct);
        List<StockCountItem> items = [];
        // UOM: an untracked product gets one row per unit.
        foreach (var group in rows.GroupBy(r => (r.ProductId, BatchId: r.Implicit ? (Guid?)null : r.BatchId, r.UnitOfMeasureId)))
        {
            Result<StockCountItem> item = StockCountItem.Create(
                count.Id, group.Key.ProductId, group.Key.BatchId, group.Sum(r => r.Quantity), null, group.Key.UnitOfMeasureId);
            if (item.IsFailure)
            {
                return Result.Failure<StockCountCreated>(item.Error);
            }

            items.Add(item.Value!);
        }

        // An opening count also lists every active, non-lendable product it doesn't hold yet (one zero row each).
        if (command.IsOpening)
        {
            HashSet<Guid> held = [.. items.Select(i => i.ProductId)];
            // UOM: in its default unit; an item with no default unit is added by hand with a unit.
            var others = await db.Products.Where(p => p.IsActive && !p.IsLendable && p.UnitOfMeasureId != null)
                .Select(p => new { p.Id, UnitId = p.UnitOfMeasureId!.Value }).ToListAsync(ct);
            foreach (var other in others.Where(p => !held.Contains(p.Id)))
            {
                Result<StockCountItem> item = StockCountItem.Create(count.Id, other.Id, null, 0m, null, other.UnitId);
                if (item.IsFailure)
                {
                    return Result.Failure<StockCountCreated>(item.Error);
                }

                items.Add(item.Value!);
            }
        }

        db.StockCountItems.AddRange(items);
        await db.SaveChangesAsync(ct);
        return Result.Success(new StockCountCreated(count.Id, count.Number, count.Status.ToString()));
    }
}

internal sealed class UpdateStockCountValidator : AbstractValidator<UpdateStockCountCommand>
{
    public UpdateStockCountValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined(r, out CountReason _)).WithMessage("سبب الجرد غير صحيح.");
        RuleFor(c => c.Reason).Must(r => !EnumInput.TryParseDefined(r, out CountReason reason) || reason != CountReason.TransitLoss)
            .WithMessage("عجز النقل يُسجَّل تلقائيًا عند استلام التحويل.");
        RuleFor(c => c.ReasonText).MaximumLength(500);
        RuleFor(c => c.Notes).MaximumLength(1000);
        RuleFor(c => c.Lines).NotNull().Must(l => l.Count <= 5000).WithMessage("الحد الأقصى 5000 سطر.");
        RuleForEach(c => c.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x).Must(x => x.ItemId is not null || x.ProductId is not null).WithMessage("حدد السطر أو الصنف.");
            l.RuleFor(x => x.CountedQuantity).GreaterThanOrEqualTo(0).PrecisionScale(18, 3, true).When(x => x.CountedQuantity is not null);
            l.RuleFor(x => x.UnitValue).GreaterThanOrEqualTo(0).PrecisionScale(18, 2, true).When(x => x.UnitValue is not null);
            l.RuleFor(x => x.BatchNumber).MaximumLength(50);
        }).When(c => c.Lines is not null);
    }
}

/// <summary><c>PUT stock-counts/{id}</c>: Draft only; the header, the counted quantities, added rows (their system quantity is
/// read now, like the old AddAdjustmentItem) and removed rows (a Draft row - the N6 BR-007 exception).</summary>
internal sealed class UpdateStockCountHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers)
    : ICommandHandler<UpdateStockCountCommand>
{
    public async Task<Result> HandleAsync(UpdateStockCountCommand command, CancellationToken ct = default)
    {
        await StockCountRules.LockAsync(db, command.Id, ct);
        StockCount? count = await db.StockCounts.FirstOrDefaultAsync(c => c.Id == command.Id && c.IsActive, ct);
        if (count is null)
        {
            return Result.Failure(StockCountErrors.NotFound);
        }

        Result gate = await StockCountRules.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, count.WarehouseId, InventoryPermissions.StockCounts.Create, ct);
        if (gate.IsFailure)
        {
            return gate;
        }

        if (command.CountDate > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure(StockEntryErrors.DateInFuture);
        }

        EnumInput.TryParseDefined(command.Reason, out CountReason reason);
        Result header = count.UpdateHeader(command.CountDate, reason, command.ReasonText, command.Notes);
        if (header.IsFailure)
        {
            return header;
        }

        List<StockCountItem> items = await db.StockCountItems.Where(i => i.CountId == count.Id).ToListAsync(ct);

        // Review S3 C-1: an opening row's supplier exists and is active (it is stamped on the new batch).
        Guid[] supplierIds = [.. command.Lines.Where(l => l.SupplierId is not null).Select(l => l.SupplierId!.Value).Distinct()];
        if (supplierIds.Length > 0)
        {
            HashSet<Guid> active = [.. (await suppliers.GetAsync(supplierIds, ct)).Where(x => x.IsActive).Select(x => x.Id)];
            if (supplierIds.Any(id => !active.Contains(id)))
            {
                return Result.Failure(StockCountErrors.SupplierNotFound);
            }
        }

        // Review S3 C-4: the products and batches the request names, in one query each.
        Guid[] productIds = [.. command.Lines.Where(l => l.ProductId is not null).Select(l => l.ProductId!.Value).Union(items.Select(i => i.ProductId)).Distinct()];
        Dictionary<Guid, Product> products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        Guid[] batchIds = [.. command.Lines.Where(l => l.BatchId is not null).Select(l => l.BatchId!.Value).Distinct()];
        Dictionary<Guid, (Guid ProductId, Guid UnitId)> batches = (await db.ProductBatches.AsNoTracking().Where(b => batchIds.Contains(b.Id))
            .Select(b => new { b.Id, b.ProductId, b.UnitOfMeasureId }).ToListAsync(ct)).ToDictionary(b => b.Id, b => (b.ProductId, b.UnitOfMeasureId));
        Guid[] lineUnitIds = [.. command.Lines.Where(l => l.UnitOfMeasureId is not null).Select(l => l.UnitOfMeasureId!.Value).Distinct()];
        HashSet<Guid> activeUnits = [.. await db.UnitsOfMeasure.Where(u => lineUnitIds.Contains(u.Id) && u.IsActive).Select(u => u.Id).ToListAsync(ct)];
        foreach (Guid removed in command.RemoveItemIds ?? [])
        {
            StockCountItem? row = items.FirstOrDefault(i => i.Id == removed);
            if (row is null)
            {
                return Result.Failure(StockCountErrors.ItemNotFound);
            }

            db.StockCountItems.Remove(row);
            items.Remove(row);
        }

        foreach (StockCountLineInput line in command.Lines)
        {
            StockCountItem row;
            if (line.ItemId is { } itemId)
            {
                StockCountItem? existing = items.FirstOrDefault(i => i.Id == itemId);
                if (existing is null)
                {
                    return Result.Failure(StockCountErrors.ItemNotFound);
                }

                row = existing;
            }
            else
            {
                Product? product = products.GetValueOrDefault(line.ProductId!.Value);
                if (product is null)
                {
                    return Result.Failure(StockCountErrors.ProductNotFound);
                }

                // INV-FIX-2/C5(b): an untracked product is counted whole (no batch); a tracked product names its batch, except a
                // new opening batch (no batch yet - the opening fields describe it).
                if (!product.IsBatchTracked && line.BatchId is not null)
                {
                    return Result.Failure(StockCountErrors.BatchNotAllowedForUntrackedProduct);
                }

                if (product.IsBatchTracked && line.BatchId is null && !count.IsOpening)
                {
                    return Result.Failure(StockCountErrors.BatchRequired);
                }

                Guid? batchUnit = null;
                if (line.BatchId is { } batchId)
                {
                    if (!batches.TryGetValue(batchId, out (Guid ProductId, Guid UnitId) batchInfo) || batchInfo.ProductId != product.Id)
                    {
                        return Result.Failure(StockCountErrors.BatchNotFound);
                    }

                    batchUnit = batchInfo.UnitId;
                }

                // UOM: the row's unit - the caller's, else the named batch's, else the product's default.
                if (line.UnitOfMeasureId is { } given && !activeUnits.Contains(given) && given != batchUnit && given != product.UnitOfMeasureId)
                {
                    return Result.Failure(StockCountErrors.UnitNotFound);
                }

                Guid? unitId = line.UnitOfMeasureId ?? batchUnit ?? product.UnitOfMeasureId;
                if (unitId is null)
                {
                    return Result.Failure(StockCountErrors.UnitRequired);
                }

                if (batchUnit is { } own && own != unitId)
                {
                    return Result.Failure(StockEntryErrors.BatchUnitMismatch);
                }

                if (items.Any(i => i.ProductId == product.Id && i.BatchId == line.BatchId && i.UnitOfMeasureId == unitId))
                {
                    return Result.Failure(StockCountErrors.DuplicateLine(product.Id, line.BatchId, unitId));
                }

                decimal system = await StockCountRules.SystemQuantityAsync(db, warehouseContext, count.WarehouseId, product.Id, line.BatchId, unitId.Value, ct);
                Result<StockCountItem> added = StockCountItem.Create(count.Id, product.Id, line.BatchId, system, null, unitId.Value);
                if (added.IsFailure)
                {
                    return Result.Failure(added.Error);
                }

                row = added.Value!;
                db.StockCountItems.Add(row);
                items.Add(row);
            }

            // D12: a lendable product is counted by its units, never here (review S3 C-3: only a counted row is refused).
            if (line.CountedQuantity is not null && products.GetValueOrDefault(row.ProductId)?.IsLendable == true)
            {
                return Result.Failure(ProductErrors.IsLendable);
            }

            if (line.CountedQuantity is { } counted && !await QuantityRules.IsAllowedForUnitAsync(db, row.UnitOfMeasureId, counted, ct))
            {
                return Result.Failure(StockCountErrors.QuantityMustBeInteger);
            }

            Result set = row.SetCounted(line.CountedQuantity, Guid.Parse(currentUser.UserId!));
            if (set.IsFailure)
            {
                return set;
            }

            if (count.IsOpening)
            {
                Result opening = row.SetOpening(line.UnitValue, line.SupplierId, line.BatchNumber, line.ExpiryDate);
                if (opening.IsFailure)
                {
                    return opening;
                }
            }
        }

        count.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary><c>DELETE stock-counts/{id}</c>: a Draft is discarded (soft delete, BR-007).</summary>
internal sealed class DeleteStockCountHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : ICommandHandler<DeleteStockCountCommand>
{
    public async Task<Result> HandleAsync(DeleteStockCountCommand command, CancellationToken ct = default)
    {
        await StockCountRules.LockAsync(db, command.Id, ct);
        StockCount? count = await db.StockCounts.FirstOrDefaultAsync(c => c.Id == command.Id && c.IsActive, ct);
        if (count is null)
        {
            return Result.Failure(StockCountErrors.NotFound);
        }

        Result gate = await StockCountRules.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, count.WarehouseId, InventoryPermissions.StockCounts.Create, ct);
        if (gate.IsFailure)
        {
            return gate;
        }

        Result deleted = count.Delete();
        if (deleted.IsFailure)
        {
            return deleted;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary><c>POST stock-counts/{id}/submit</c>: ConfirmAdjustmentHandler ported (§2.6) - the compare-and-set per counted row
/// (a stale snapshot is refused, never re-based), the untracked decrease oldest batch first, the untracked increase into the
/// unattributed implicit batch (an opening count: the batch of the given supplier and value), a new opening batch for a
/// tracked row with no batch, and the AdjustmentApprovalThreshold second confirmer (INV-FIX-7/R1: 0 = off).</summary>
internal sealed class SubmitStockCountHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SubmitStockCountCommand, StockCountCreated>
{
    public async Task<Result<StockCountCreated>> HandleAsync(SubmitStockCountCommand command, CancellationToken ct = default)
    {
        await StockCountRules.LockAsync(db, command.Id, ct);
        StockCount? count = await db.StockCounts.FirstOrDefaultAsync(c => c.Id == command.Id && c.IsActive, ct);
        if (count is null)
        {
            return Result.Failure<StockCountCreated>(StockCountErrors.NotFound);
        }

        Result gate = await StockCountRules.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, count.WarehouseId, InventoryPermissions.StockCounts.Submit, ct);
        if (gate.IsFailure)
        {
            return Result.Failure<StockCountCreated>(gate.Error);
        }

        Result active = await WarehouseActiveRule.EnsureActiveAsync(db, count.WarehouseId, ct); // RVF
        if (active.IsFailure)
        {
            return Result.Failure<StockCountCreated>(active.Error);
        }

        if (count.Status != StockCountStatus.Draft)
        {
            return Result.Failure<StockCountCreated>(StockCountErrors.NotDraft);
        }

        List<StockCountItem> counted = await db.StockCountItems.Where(i => i.CountId == count.Id && i.CountedQuantity != null).ToListAsync(ct);
        if (counted.Count == 0)
        {
            return Result.Failure<StockCountCreated>(StockCountErrors.NoItems);
        }

        // LR-FIX-1 (D12): FOR SHARE on the products, then the lendable re-check.
        if (await LendableStockGap.AnyLendableAsync(db, [.. counted.Select(i => i.ProductId).Distinct()], ct))
        {
            return Result.Failure<StockCountCreated>(ProductErrors.IsLendable);
        }

        // INV-FIX-1/B5: a duplicate (product, batch) would apply the same delta twice.
        if (counted.GroupBy(i => (i.ProductId, i.BatchId, i.UnitOfMeasureId)).FirstOrDefault(g => g.Count() > 1) is { } duplicate)
        {
            return Result.Failure<StockCountCreated>(StockCountErrors.DuplicateLine(duplicate.Key.ProductId, duplicate.Key.BatchId, duplicate.Key.UnitOfMeasureId));
        }

        // INV-FIX-7/R1 (owner's M13): threshold 0 = the gate is off.
        var employeeId = Guid.Parse(currentUser.UserId!);
        decimal threshold = await InventorySettingsReader.GetDecimalAsync(db, SettingKeys.AdjustmentApprovalThreshold, 0m, ct);
        // RVF: compared line by line - a sum would add kilograms to boxes - and the person who entered the quantities is blocked
        // as well as the creator (FIN-F3's preparer rule).
        bool overThreshold = counted.Any(i => Math.Abs(i.Difference) > threshold);
        if (threshold > 0 && overThreshold && (count.CreatedByEmployeeId == employeeId || counted.Any(i => i.EnteredByEmployeeId == employeeId)))
        {
            return Result.Failure<StockCountCreated>(StockCountErrors.CannotSubmitOwnCount);
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        Dictionary<Guid, Product> products = await db.Products.Where(p => counted.Select(i => i.ProductId).Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        foreach (StockCountItem item in counted.OrderBy(i => i.ProductId).ThenBy(i => i.BatchId).ThenBy(i => i.UnitOfMeasureId))
        {
            Product product = products[item.ProductId];
            if (count.IsOpening && item.CountedQuantity > 0)
            {
                product.SetDefaultUnitIfMissing(item.UnitOfMeasureId); // RVF: like a receipt - the kitchen / PO gates need a default
            }

            Result applied = item.BatchId is { } batchId
                ? await ApplyBatchCountAsync(db, count, item, batchId, now, employeeId, ct)
                : product.IsBatchTracked
                    ? await ApplyNewOpeningBatchAsync(db, count, item, product, now, employeeId, ct)
                    : await ApplyUntrackedCountAsync(db, warehouseContext, count, item, now, employeeId, ct);
            if (applied.IsFailure)
            {
                return Result.Failure<StockCountCreated>(applied.Error);
            }
        }

        Result submitted = count.Submit(employeeId, now);
        if (submitted.IsFailure)
        {
            return Result.Failure<StockCountCreated>(submitted.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(new StockCountCreated(count.Id, count.Number, count.Status.ToString()));
    }

    /// <summary>INV-FIX-1/B5 compare-and-set (it runs even for a zero difference: a moved row is still stale).</summary>
    private static async Task<Result> ApplyBatchCountAsync(
        InventoryDbContext db, StockCount count, StockCountItem item, Guid batchId, DateTime now, Guid employeeId, CancellationToken ct)
    {
        decimal countedQuantity = item.CountedQuantity!.Value;
        if (!await StockEngine.TryApplyCountAsync(db, item.ProductId, count.WarehouseId, batchId, item.SystemQuantity, countedQuantity, ct))
        {
            return Result.Failure(StockCountErrors.StockChangedSinceCount(item.ProductId, item.UnitOfMeasureId));
        }

        if (item.Difference != 0)
        {
            StockTransactionWriter.Record(db, item.ProductId, count.WarehouseId, batchId, item.Difference, StockTransactionType.Adjustment, now,
                StockCountRules.SourceDocumentType, count.Id, employeeId);
        }

        return Result.Success();
    }

    /// <summary>An opening row of a tracked product with no batch yet: a new batch from the row's number (or B-…), expiry,
    /// supplier and value (INV-FIX-7/R6: an expiry path is required).</summary>
    private static async Task<Result> ApplyNewOpeningBatchAsync(
        InventoryDbContext db, StockCount count, StockCountItem item, Product product, DateTime now, Guid employeeId, CancellationToken ct)
    {
        decimal quantity = item.CountedQuantity!.Value;
        if (quantity == 0)
        {
            return Result.Success();
        }

        if (!count.IsOpening)
        {
            return Result.Failure(StockCountErrors.BatchRequired);
        }

        if (item.ExpiryDate is null && product.ShelfLifeDays is null)
        {
            return Result.Failure(StockCountErrors.ExpiryRequired);
        }

        string number = item.BatchNumber ?? $"B-{DateOnly.FromDateTime(now):yyMMdd}-{count.Number[(count.Number.IndexOf('-') + 1)..]}-{item.Id.ToString("N")[^8..]}"; // RVF: the id's random tail (the first 4 of a v7 id are a timestamp)
        if (number == ProductBatch.UntrackedBatchNumber)
        {
            return Result.Failure(StockEntryErrors.ReservedBatchNumber);
        }

        if (await db.ProductBatches.AnyAsync(b => b.ProductId == product.Id && b.BatchNumber == number, ct))
        {
            return Result.Failure(StockCountErrors.BatchNumberTaken);
        }

        DateOnly? expiry = item.ExpiryDate ?? DateOnly.FromDateTime(now).AddDays(product.ShelfLifeDays!.Value);
        Result<ProductBatch> batch = ProductBatch.Create(product.Id, number, expiry, null, item.SupplierId, null, item.UnitValue, item.UnitOfMeasureId);
        if (batch.IsFailure)
        {
            return Result.Failure(batch.Error);
        }

        db.ProductBatches.Add(batch.Value!);
        await db.SaveChangesAsync(ct);
        await StockEngine.IncrementAsync(db, product.Id, count.WarehouseId, batch.Value!.Id, quantity, ct);
        StockTransactionWriter.Record(db, product.Id, count.WarehouseId, batch.Value!.Id, quantity, StockTransactionType.Adjustment, now,
            StockCountRules.SourceDocumentType, count.Id, employeeId);
        return Result.Success();
    }

    /// <summary>ApplyUntrackedProductCountAsync ported: lock the implicit rows FOR UPDATE, re-sum (stale → refused), take a
    /// decrease oldest batch first, put an increase into the unattributed implicit batch - an opening count into the batch of
    /// the given supplier and value.</summary>
    private static async Task<Result> ApplyUntrackedCountAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, StockCount count, StockCountItem item, DateTime now, Guid employeeId, CancellationToken ct)
    {
        List<Guid> locked = await db.Database.SqlQuery<Guid>($"""
            SELECT s."BatchId" AS "Value"
            FROM inv."Stock" s
            JOIN inv."ProductBatches" b ON b."Id" = s."BatchId"
            WHERE s."ProductId" = {item.ProductId} AND s."WarehouseId" = {count.WarehouseId} AND b."BatchNumber" = {ProductBatch.UntrackedBatchNumber}
              AND b."UnitOfMeasureId" = {item.UnitOfMeasureId}
            ORDER BY s."BatchId"
            FOR UPDATE OF s
            """).ToListAsync(ct);
        var rows = locked.Count == 0
            ? []
            : await db.Stock.ApplyWarehouseScope(warehouseContext)
                .Where(s => s.ProductId == item.ProductId && s.WarehouseId == count.WarehouseId && locked.Contains(s.BatchId))
                .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new { s.BatchId, s.Quantity, b.CreatedAtUtc })
                .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.BatchId)
                .ToListAsync(ct);
        if (rows.Sum(r => r.Quantity) != item.SystemQuantity)
        {
            return Result.Failure(StockCountErrors.StockChangedSinceCount(item.ProductId, item.UnitOfMeasureId));
        }

        decimal difference = item.Difference;
        if (difference < 0)
        {
            decimal remaining = -difference;
            foreach (var row in rows)
            {
                if (remaining <= 0)
                {
                    break;
                }

                decimal take = Math.Min(row.Quantity, remaining);
                if (take <= 0)
                {
                    continue;
                }

                if (!await StockEngine.TryDecrementAsync(db, item.ProductId, count.WarehouseId, row.BatchId, take, ct))
                {
                    return Result.Failure(StockCountErrors.StockChangedSinceCount(item.ProductId, item.UnitOfMeasureId));
                }

                StockTransactionWriter.Record(db, item.ProductId, count.WarehouseId, row.BatchId, -take, StockTransactionType.Adjustment, now,
                    StockCountRules.SourceDocumentType, count.Id, employeeId);
                remaining -= take;
            }
        }
        else if (difference > 0)
        {
            ProductBatch target = count.IsOpening
                ? await BatchResolver.GetOrCreateImplicitBatchAsync(db, item.ProductId, item.SupplierId, item.UnitValue, item.UnitOfMeasureId, ct)
                : await BatchResolver.GetOrCreateImplicitBatchAsync(db, item.ProductId, supplierId: null, unitValue: null, item.UnitOfMeasureId, ct);
            await StockEngine.IncrementAsync(db, item.ProductId, count.WarehouseId, target.Id, difference, ct);
            StockTransactionWriter.Record(db, item.ProductId, count.WarehouseId, target.Id, difference, StockTransactionType.Adjustment, now,
                StockCountRules.SourceDocumentType, count.Id, employeeId);
        }

        return Result.Success();
    }
}

internal sealed class CancelStockCountValidator : AbstractValidator<CancelStockCountCommand>
{
    public CancelStockCountValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإلغاء مطلوب.").MaximumLength(500);
    }
}

/// <summary><c>POST stock-counts/{id}/cancel</c> (§2.6, new - the old adjustment had no confirmed cancel): reverses the count's
/// own ledger rows, only while what it added is still in place (<c>StockCount.AlreadyMovedOn</c>).</summary>
internal sealed class CancelStockCountHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelStockCountCommand>
{
    public async Task<Result> HandleAsync(CancelStockCountCommand command, CancellationToken ct = default)
    {
        await StockCountRules.LockAsync(db, command.Id, ct);
        StockCount? count = await db.StockCounts.FirstOrDefaultAsync(c => c.Id == command.Id && c.IsActive, ct);
        if (count is null)
        {
            return Result.Failure(StockCountErrors.NotFound);
        }

        Result gate = await StockCountRules.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, count.WarehouseId, InventoryPermissions.StockCounts.Submit, ct);
        if (gate.IsFailure)
        {
            return gate;
        }

        if (count.Status != StockCountStatus.Submitted)
        {
            return Result.Failure(StockCountErrors.NotSubmitted);
        }

        List<StockTransaction> original = await db.StockTransactions.ApplyWarehouseScope(warehouseContext)
            .Where(t => t.SourceDocumentType == StockCountRules.SourceDocumentType && t.SourceDocumentId == count.Id
                && t.TransactionType != StockTransactionType.Reversal && t.ReversalOfTransactionId == null)
            .ToListAsync(ct);
        foreach (IGrouping<(Guid ProductId, Guid BatchId), StockTransaction> group in original.Where(t => t.Quantity > 0).GroupBy(t => (t.ProductId, t.BatchId)))
        {
            decimal available = await db.Stock.ApplyWarehouseScope(warehouseContext)
                .Where(s => s.ProductId == group.Key.ProductId && s.WarehouseId == count.WarehouseId && s.BatchId == group.Key.BatchId)
                .Select(s => s.Quantity).FirstOrDefaultAsync(ct);
            if (available < group.Sum(t => t.Quantity))
            {
                return Result.Failure(StockCountErrors.AlreadyMovedOn);
            }
        }

        if (await LendableStockGap.AnyLendableAsync(db, [.. original.Select(t => t.ProductId).Distinct()], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (StockTransaction transaction in original.OrderBy(t => t.ProductId).ThenBy(t => t.BatchId))
        {
            if (transaction.Quantity > 0)
            {
                if (!await StockEngine.TryDecrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, transaction.Quantity, ct))
                {
                    return Result.Failure(StockCountErrors.AlreadyMovedOn);
                }
            }
            else if (transaction.Quantity < 0)
            {
                await StockEngine.IncrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, -transaction.Quantity, ct);
            }

            StockTransactionWriter.Reverse(db, transaction, now, employeeId);
        }

        Result cancelled = count.Cancel(employeeId, command.Reason, now);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class GetStockCountsValidator : AbstractValidator<GetStockCountsQuery>
{
    public GetStockCountsValidator()
    {
        RuleFor(q => q.Page).GreaterThanOrEqualTo(1);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 200);
        RuleFor(q => q.Status).Must(s => string.IsNullOrWhiteSpace(s) || EnumInput.TryParseDefined(s, out StockCountStatus _))
            .WithMessage("حالة الجرد غير صحيحة.");
        RuleFor(q => q.Q).MaximumLength(100);
    }
}

internal sealed class GetStockCountsHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetStockCountsQuery, StockCountPage>
{
    public async Task<Result<StockCountPage>> HandleAsync(GetStockCountsQuery query, CancellationToken ct = default)
    {
        IQueryable<StockCount> counts = db.StockCounts.ApplyWarehouseScope(warehouseContext).AsNoTracking().Where(c => c.IsActive);
        if (query.WarehouseId is { } warehouseId)
        {
            counts = counts.Where(c => c.WarehouseId == warehouseId);
        }

        if (!string.IsNullOrWhiteSpace(query.Status) && EnumInput.TryParseDefined(query.Status, out StockCountStatus status))
        {
            counts = counts.Where(c => c.Status == status);
        }

        if (query.IsOpening is { } opening)
        {
            counts = counts.Where(c => c.IsOpening == opening);
        }

        if (query.FromDate is { } from)
        {
            counts = counts.Where(c => c.CountDate >= from);
        }

        if (query.ToDate is { } to)
        {
            counts = counts.Where(c => c.CountDate <= to);
        }

        if (LikePattern.Contains(query.Q) is { } pattern)
        {
            counts = counts.Where(c => EF.Functions.ILike(c.Number, pattern, LikePattern.EscapeChar));
        }

        int total = await counts.CountAsync(ct);
        var page = await counts.OrderByDescending(c => c.CountDate).ThenByDescending(c => c.Number)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(c => new
            {
                c.Id,
                c.Number,
                c.WarehouseId,
                c.CountDate,
                c.IsOpening,
                c.Reason,
                c.Status,
                c.CreatedByEmployeeId,
                c.CreatedAtUtc,
                Lines = db.StockCountItems.Count(i => i.CountId == c.Id),
                Counted = db.StockCountItems.Count(i => i.CountId == c.Id && i.CountedQuantity != null),
                Difference = db.StockCountItems.Where(i => i.CountId == c.Id && i.CountedQuantity != null).Sum(i => (decimal?)(i.CountedQuantity!.Value - i.SystemQuantity)) ?? 0m,
            })
            .ToListAsync(ct);
        return Result.Success(new StockCountPage(
            [.. page.Select(c => new StockCountSummary(c.Id, c.Number, c.WarehouseId, c.CountDate, c.IsOpening, c.Reason.ToString(), c.Status.ToString(),
                c.Lines, c.Counted, c.Difference, c.CreatedByEmployeeId, c.CreatedAtUtc))],
            total));
    }
}

internal sealed class GetStockCountHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser)
    : IQueryHandler<GetStockCountQuery, StockCountDetail>
{
    public async Task<Result<StockCountDetail>> HandleAsync(GetStockCountQuery query, CancellationToken ct = default)
    {
        StockCount? count = await db.StockCounts.ApplyWarehouseScope(warehouseContext).AsNoTracking().FirstOrDefaultAsync(c => c.Id == query.Id && c.IsActive, ct);
        if (count is null)
        {
            return Result.Failure<StockCountDetail>(StockCountErrors.NotFound);
        }

        var items = await db.StockCountItems.AsNoTracking().Where(i => i.CountId == count.Id)
            .GroupJoin(db.ProductBatches, i => i.BatchId, b => b.Id, (i, b) => new { i, b })
            .SelectMany(x => x.b.DefaultIfEmpty(), (x, b) => new { x.i, BatchNumber = b != null ? b.BatchNumber : null, Expiry = b != null ? b.ExpiryDate : null })
            .OrderBy(x => x.i.ProductId).ThenBy(x => x.i.BatchId).ThenBy(x => x.i.UnitOfMeasureId)
            .ToListAsync(ct);
        // UOM: each row's own unit.
        Dictionary<Guid, (string NameAr, bool AllowsFractions)> units = await db.UnitsOfMeasure.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => (u.NameAr, u.AllowsFractions), ct);
        List<StockTransaction> ledger = await db.StockTransactions.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .Where(t => t.SourceDocumentType == StockCountRules.SourceDocumentType && t.SourceDocumentId == count.Id)
            .OrderBy(t => t.TransactionDate).ThenBy(t => t.Id).ToListAsync(ct);

        decimal threshold = await InventorySettingsReader.GetDecimalAsync(db, SettingKeys.AdjustmentApprovalThreshold, 0m, ct);
        decimal total = items.Where(x => x.i.CountedQuantity is not null).Sum(x => Math.Abs(x.i.Difference));
        bool needsSecond = threshold > 0 && total > threshold;

        // Review S3 C-2: the kitchen side only acts on a kitchen store (the G5 guard decides the managed-from mode at the call).
        bool kitchenSide = currentUser.HasPermission(KitchenPermissions.Store.Operate)
            && await db.Warehouses.AnyAsync(w => w.Id == count.WarehouseId && w.KitchenId != null, ct);
        bool Can(string p) => currentUser.HasPermission(p) || kitchenSide;
        List<string> actions = [];
        Guid me = Guid.TryParse(currentUser.UserId, out Guid id) ? id : Guid.Empty;
        switch (count.Status)
        {
            case StockCountStatus.Draft:
                if (Can(InventoryPermissions.StockCounts.Create))
                {
                    actions.AddRange(["Edit", "Delete"]);
                }

                if (Can(InventoryPermissions.StockCounts.Submit) && !(needsSecond && count.CreatedByEmployeeId == me))
                {
                    actions.Add("Submit");
                }

                break;
            case StockCountStatus.Submitted:
                if (Can(InventoryPermissions.StockCounts.Submit))
                {
                    actions.Add("Cancel");
                }

                break;
        }

        return Result.Success(new StockCountDetail(
            count.Id, count.Number, count.WarehouseId, count.CountDate, count.IsOpening, count.Reason.ToString(), count.ReasonText, count.Status.ToString(),
            count.Notes, count.CreatedByEmployeeId, count.SubmittedByEmployeeId, count.SubmittedAtUtc, count.CancelledByEmployeeId, count.CancelledAtUtc,
            count.CancelReason, needsSecond,
            [.. items.Select(x => new StockCountItemDetail(
                x.i.Id, x.i.ProductId, x.i.BatchId, x.BatchNumber, x.Expiry, x.i.SystemQuantity, x.i.CountedQuantity, x.i.Difference, x.i.UnitValue,
                x.i.SupplierId, x.i.BatchNumber, x.i.ExpiryDate, x.i.UnitOfMeasureId,
                units.TryGetValue(x.i.UnitOfMeasureId, out (string NameAr, bool AllowsFractions) u) ? u.NameAr : null, units.TryGetValue(x.i.UnitOfMeasureId, out (string NameAr, bool AllowsFractions) f) ? f.AllowsFractions : null))],
            [.. ledger.Select(t => new StockCountLedgerRow(t.Id, t.ProductId, t.BatchId, t.Quantity, t.TransactionType.ToString(), t.TransactionDate))],
            actions));
    }
}
