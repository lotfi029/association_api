using BuildingBlocks;
using Inventory.Application.Features.Products;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Products;
using Inventory.Domain.StockEntries;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.StockEntries;

/// <summary>
/// INV2 S2b: the movements S2a did not cover - a transfer's submit (D2: one step, or InTransit when the target needs
/// receiving), a family return's submit (D3: linked to an issue and capped per (product, batch), or unlinked), the receive of
/// an InTransit transfer or a kitchen return (P9: a short transfer auto-creates a Submitted Loss with no movement), and the
/// row lock every state change of an entry takes first. Ported from DispatchTransfer, ReceiveTransfer, ConfirmReturn
/// (FromBeneficiary) and ReceiveKitchenReturnReceipt (docs/INV2-GATES.md §3, §4, §7).
/// </summary>
internal static class StockEntryMovements
{
    /// <summary>RV3 (INV-F8) / INV-FIX-7/R13 shape: lock the entry row first, read it after.</summary>
    public static async Task LockAsync(InventoryDbContext db, Guid entryId, CancellationToken ct) =>
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"StockEntries\" WHERE \"Id\" = {entryId} FOR UPDATE").ToListAsync(ct);

    // ---------------------------------------------------------------- Transfer (DispatchTransfer + a one-step receive)
    public static async Task<Result> TransferAsync(StockEntryServices s, StockEntry entry, List<StockEntryItem> items, DateTime now, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        Guid source = entry.SourceWarehouseId!.Value;
        Guid target = entry.TargetWarehouseId!.Value;

        // LR-FIX-1 (D12): lendable products are only lent (FOR SHARE taken by the submitter).
        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        Warehouse? targetWarehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == target, ct);
        if (targetWarehouse is null)
        {
            return Result.Failure(WarehouseErrors.NotFound);
        }

        // TransferItems Add: FEFO over the source as of today, no source filter; an explicit batch needs the override.
        Result allocated = await StockEntryAllocation.AllocateAsync(db, s.Warehouses, entry, items, OrganizationCalendar.Today(s.Time), ct);
        if (allocated.IsFailure)
        {
            return allocated;
        }

        foreach (StockEntryItem item in items.OrderBy(i => i.ProductId).ThenBy(i => i.BatchId))
        {
            Guid batchId = item.BatchId!.Value;
            if (!await StockEngine.TryDecrementAsync(db, item.ProductId, source, batchId, item.Quantity, ct))
            {
                return Result.Failure(StockEntryErrors.InsufficientStock);
            }

            StockTransactionWriter.Record(db, item.ProductId, source, batchId, -item.Quantity, StockTransactionType.Transfer, now,
                StockEntrySubmitter.SourceDocumentType, entry.Id, s.EmployeeId);
        }

        // D2: the target asks for a receive → the goods are in transit (they belong to neither warehouse, ADR-INV-004).
        if (targetWarehouse.RequireReceiving)
        {
            return entry.MarkInTransit(s.EmployeeId, now);
        }

        // One step: the same batch arrives at the target at once (FR-TRF-003); rows in (product, batch) order (review S2b D-2).
        foreach (StockEntryItem item in items.OrderBy(i => i.ProductId).ThenBy(i => i.BatchId))
        {
            await StockEngine.IncrementAsync(db, item.ProductId, target, item.BatchId!.Value, item.Quantity, ct);
            StockTransactionWriter.Record(db, item.ProductId, target, item.BatchId!.Value, item.Quantity, StockTransactionType.Transfer, now,
                StockEntrySubmitter.SourceDocumentType, entry.Id, s.EmployeeId);
            Result received = item.Receive(item.Quantity);
            if (received.IsFailure)
            {
                return received;
            }
        }

        return entry.Submit(s.EmployeeId, now);
    }

    // ---------------------------------------------------------------- FamilyReturn (ConfirmReturn FromBeneficiary, D3)
    public static async Task<Result> FamilyReturnAsync(StockEntryServices s, StockEntry entry, List<StockEntryItem> items, DateTime now, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        Guid target = entry.TargetWarehouseId!.Value;

        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        if (entry.SourceEntryId is { } sourceId)
        {
            // INV-FIX-7/R13: lock the issue first (its cancel takes the same lock), then read it fresh.
            await LockAsync(db, sourceId, ct);
            StockEntry? issue = await db.StockEntries.ApplyWarehouseScope(s.Warehouses).AsNoTracking().FirstOrDefaultAsync(e => e.Id == sourceId && e.IsActive, ct);
            if (issue is null || issue.Status != StockEntryStatus.Submitted || issue.Purpose != StockEntryPurpose.Family)
            {
                return Result.Failure(StockEntryErrors.SourceEntryInvalid);
            }

            // RV3 (INV-F1): cap per (product, batch) = issued − already submitted returns against this issue.
            var issued = await db.StockEntryItems.AsNoTracking().Where(i => i.EntryId == sourceId)
                .GroupBy(i => new { i.ProductId, BatchId = i.BatchId!.Value })
                .Select(g => new { g.Key.ProductId, g.Key.BatchId, Quantity = g.Sum(i => i.Quantity), LastLine = g.Max(i => i.LineNo) })
                .Join(db.ProductBatches, i => i.BatchId, b => b.Id, (i, b) => new { i.ProductId, i.BatchId, i.Quantity, i.LastLine, b.ExpiryDate, b.UnitOfMeasureId })
                .ToListAsync(ct);
            var returned = await db.StockEntryItems.AsNoTracking()
                .Where(i => db.StockEntries.Any(e => e.Id == i.EntryId && e.Id != entry.Id && e.IsActive && e.SourceEntryId == sourceId
                    && e.Purpose == StockEntryPurpose.FamilyReturn && e.Status == StockEntryStatus.Submitted))
                .GroupBy(i => new { i.ProductId, BatchId = i.BatchId!.Value })
                .Select(g => new { g.Key.ProductId, g.Key.BatchId, Quantity = g.Sum(i => i.Quantity) })
                .ToListAsync(ct);
            Dictionary<(Guid, Guid), decimal> remaining = issued.ToDictionary(
                i => (i.ProductId, i.BatchId),
                i => i.Quantity - returned.Where(r => r.ProductId == i.ProductId && r.BatchId == i.BatchId).Sum(r => r.Quantity));

            // Explicit batches first (they must be the issue's), then the rest from the latest issued line backwards.
            foreach (StockEntryItem line in items.Where(i => i.BatchId is not null).ToList())
            {
                (Guid, Guid) key = (line.ProductId, line.BatchId!.Value);
                if (!remaining.TryGetValue(key, out decimal left) || left < line.Quantity)
                {
                    return Result.Failure(StockEntryErrors.ExceedsIssuedQuantity);
                }

                remaining[key] = left - line.Quantity;
            }

            foreach (StockEntryItem line in items.Where(i => i.BatchId is null).OrderBy(i => i.LineNo).ToList())
            {
                decimal needed = line.Quantity;
                bool first = true;
                // The last issued first: the latest line, then (FEFO split within a line) the latest expiry.
                // UOM: only the issue's batches of the line's unit.
                foreach (var batch in issued.Where(i => i.ProductId == line.ProductId && i.UnitOfMeasureId == line.UnitOfMeasureId).OrderByDescending(i => i.LastLine)
                             .ThenByDescending(i => i.ExpiryDate ?? DateOnly.MaxValue).ThenBy(i => i.BatchId))
                {
                    decimal left = remaining[(batch.ProductId, batch.BatchId)];
                    if (needed <= 0 || left <= 0)
                    {
                        continue;
                    }

                    decimal take = Math.Min(left, needed);
                    remaining[(batch.ProductId, batch.BatchId)] = left - take;
                    if (first)
                    {
                        Result narrowed = line.Narrow(batch.BatchId, take);
                        if (narrowed.IsFailure)
                        {
                            return narrowed;
                        }

                        first = false;
                    }
                    else
                    {
                        Result<StockEntryItem> split = line.SplitInto(batch.BatchId, take);
                        if (split.IsFailure)
                        {
                            return Result.Failure(split.Error);
                        }

                        db.StockEntryItems.Add(split.Value!);
                        items.Add(split.Value!);
                    }

                    needed -= take;
                }

                if (needed > 0)
                {
                    return Result.Failure(StockEntryErrors.ExceedsIssuedQuantity);
                }
            }
        }
        else
        {
            // RVF (gap): an unlinked return is capped per (product, unit) by what the family was ever issued minus what it already
            // returned (linked or not). The family's issues are locked in id order first - the linked return's and the issue
            // cancel's lock - so two returns for one family can't both use the same remainder.
            Guid familyId = entry.FamilyId!.Value;
            await db.Database.SqlQuery<Guid>($@"SELECT ""Id"" AS ""Value"" FROM inv.""StockEntries""
                WHERE ""FamilyId"" = {familyId} AND ""Purpose"" = {(byte)StockEntryPurpose.Family} AND ""Status"" = {(byte)StockEntryStatus.Submitted}
                ORDER BY ""Id"" FOR UPDATE").ToListAsync(ct);
            var issuedToFamily = await db.StockEntryItems.AsNoTracking()
                .Where(i => db.StockEntries.Any(e => e.Id == i.EntryId && e.IsActive && e.FamilyId == familyId
                    && e.Purpose == StockEntryPurpose.Family && e.Status == StockEntryStatus.Submitted))
                .GroupBy(i => new { i.ProductId, i.UnitOfMeasureId })
                .Select(g => new { g.Key.ProductId, g.Key.UnitOfMeasureId, Quantity = g.Sum(i => i.Quantity) })
                .ToListAsync(ct);
            var returnedByFamily = await db.StockEntryItems.AsNoTracking()
                .Where(i => db.StockEntries.Any(e => e.Id == i.EntryId && e.Id != entry.Id && e.IsActive && e.FamilyId == familyId
                    && e.Purpose == StockEntryPurpose.FamilyReturn && e.Status == StockEntryStatus.Submitted))
                .GroupBy(i => new { i.ProductId, i.UnitOfMeasureId })
                .Select(g => new { g.Key.ProductId, g.Key.UnitOfMeasureId, Quantity = g.Sum(i => i.Quantity) })
                .ToListAsync(ct);
            foreach (var wanted in items.GroupBy(i => new { i.ProductId, i.UnitOfMeasureId }).Select(g => new { g.Key.ProductId, g.Key.UnitOfMeasureId, Quantity = g.Sum(i => i.Quantity) }))
            {
                decimal cap = issuedToFamily.Where(x => x.ProductId == wanted.ProductId && x.UnitOfMeasureId == wanted.UnitOfMeasureId).Sum(x => x.Quantity)
                    - returnedByFamily.Where(x => x.ProductId == wanted.ProductId && x.UnitOfMeasureId == wanted.UnitOfMeasureId).Sum(x => x.Quantity);
                if (wanted.Quantity > cap)
                {
                    return Result.Failure(StockEntryErrors.ExceedsIssuedQuantity);
                }
            }

            // D3, unlinked: an explicit batch, or (untracked product) the one unattributed implicit batch.
            Guid[] productIds = [.. items.Select(i => i.ProductId).Distinct()];
            Dictionary<Guid, Product> products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            foreach (StockEntryItem line in items.Where(i => i.BatchId is null))
            {
                if (products[line.ProductId].IsBatchTracked)
                {
                    return Result.Failure(StockEntryErrors.BatchNotFound);
                }

                ProductBatch implicitBatch = await BatchResolver.GetOrCreateImplicitBatchAsync(db, line.ProductId, null, null, line.UnitOfMeasureId!.Value, ct);
                line.AssignBatch(implicitBatch.Id);
            }
        }

        foreach (StockEntryItem item in items.OrderBy(i => i.ProductId).ThenBy(i => i.BatchId))
        {
            await StockEngine.IncrementAsync(db, item.ProductId, target, item.BatchId!.Value, item.Quantity, ct);
            StockTransactionWriter.Record(db, item.ProductId, target, item.BatchId!.Value, item.Quantity, StockTransactionType.Return, now,
                StockEntrySubmitter.SourceDocumentType, entry.Id, s.EmployeeId);
        }

        return Result.Success();
    }

    // ---------------------------------------------------------------- Receive (ReceiveTransfer / ReceiveKitchenReturnReceipt)
    public static async Task<Result> ReceiveAsync(
        StockEntryServices s, StockEntry entry, IReadOnlyList<(Guid ItemId, decimal Received)>? received, string? reason, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        bool transfer = entry.IsTransfer;
        if (!(transfer && entry.Status == StockEntryStatus.InTransit
              || entry.Purpose == StockEntryPurpose.KitchenReturn && entry.Status == StockEntryStatus.Draft))
        {
            return Result.Failure(StockEntryErrors.NotReceivable);
        }

        List<StockEntryItem> items = await db.StockEntryItems.Where(i => i.EntryId == entry.Id).ToListAsync(ct);
        var byId = (received ?? []).ToDictionary(r => r.ItemId, r => r.Received);
        if (byId.Keys.Any(id => items.All(i => i.Id != id)))
        {
            return Result.Failure(StockEntryErrors.ItemNotFound);
        }

        // LR-FIX-2: a kitchen return puts stock back (a lendable product never travels this way).
        if (!transfer && await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        DateTime now = s.Time.GetUtcNow().UtcDateTime;
        Guid target = entry.TargetWarehouseId!.Value;
        Result targetActive = await WarehouseActiveRule.EnsureActiveAsync(s.Db, target, ct); // RVF
        if (targetActive.IsFailure)
        {
            return targetActive;
        }

        List<(StockEntryItem Item, decimal Short)> shortfalls = [];
        foreach (StockEntryItem item in items)
        {
            decimal qty = byId.TryGetValue(item.Id, out decimal r) ? r : item.Quantity;
            if (qty < 0 || qty > item.Quantity)
            {
                return Result.Failure(StockEntryErrors.ReceivedQuantityInvalid);
            }

            // RV3 (INV-F5) on the received quantity - a transfer's and (RVF) a kitchen return's alike.
            if (qty > 0 && !await QuantityRules.IsAllowedForUnitAsync(db, item.UnitOfMeasureId!.Value, qty, ct))
            {
                return Result.Failure(StockEntryErrors.QuantityMustBeInteger);
            }

            if (qty < item.Quantity)
            {
                shortfalls.Add((item, item.Quantity - qty));
            }
        }

        if (shortfalls.Count > 0 && string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(StockEntryErrors.ShortfallReasonRequired);
        }

        StockTransactionType type = transfer ? StockTransactionType.Transfer : StockTransactionType.KitchenReturn;
        foreach (StockEntryItem item in items.OrderBy(i => i.ProductId).ThenBy(i => i.BatchId))
        {
            decimal qty = byId.TryGetValue(item.Id, out decimal r) ? r : item.Quantity;
            Result set = item.Receive(qty);
            if (set.IsFailure)
            {
                return set;
            }

            if (qty > 0)
            {
                // FR-TRF-003 / D-KIT-18: the same batch arrives.
                await StockEngine.IncrementAsync(db, item.ProductId, target, item.BatchId!.Value, qty, ct);
                StockTransactionWriter.Record(db, item.ProductId, target, item.BatchId!.Value, qty, type, now,
                    StockEntrySubmitter.SourceDocumentType, entry.Id, s.EmployeeId);
            }
        }

        // P9 (INV-FIX-3/H3 shape): a short transfer records an automatic Submitted Loss against the source, linked to the
        // transfer, that moves no stock - the source already lost the full quantity at submit. RVF (gap): a short kitchen
        // return records the same kind of Loss against the receiving warehouse, so its shortfall is attributable too.
        if (shortfalls.Count > 0)
        {
            Result loss = await TransitLossAsync(s, entry, shortfalls, reason!, now, ct);
            if (loss.IsFailure)
            {
                return loss;
            }
        }

        return entry.Receive(s.EmployeeId, OrganizationCalendar.Today(s.Time), now, reason);
    }

    // AMS0002: a system-authored record - the caller passed the G5 receive gate on the transfer's target; the loss row is
    // the transfer's own shortfall against its source and reads no other document (INV2-S2b, CLAUDE.md non-handler list).
#pragma warning disable AMS0002
    private static async Task<Result> TransitLossAsync(
        StockEntryServices s, StockEntry transfer, List<(StockEntryItem Item, decimal Short)> shortfalls, string reason, DateTime now, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        string text = transfer.IsTransfer
            ? $"عجز أثناء النقل {transfer.Number}: {reason.Trim()}"
            : $"عجز في مرتجع المطبخ {transfer.Number}: {reason.Trim()}";
        if (text.Length > StockEntry.ReasonMaxLength)
        {
            text = text[..StockEntry.ReasonMaxLength];
            if (char.IsHighSurrogate(text[^1]))
            {
                text = text[..^1];
            }
        }

        string number = await CreateStockEntryHandler.NextNumberAsync(db, StockEntryType.Issue, ct);
        StockEntryHeader header = new(
            StockEntryType.Issue, StockEntryPurpose.Loss, OrganizationCalendar.Today(s.Time), transfer.SourceWarehouseId ?? transfer.TargetWarehouseId, null, null, null,
            null, null, null, null, null, transfer.Id, null, null, text, transfer.Number, null);
        Result<StockEntry> created = StockEntry.CreateBySystem(number, header);
        if (created.IsFailure)
        {
            return Result.Failure(created.Error);
        }

        StockEntry loss = created.Value!;
        db.StockEntries.Add(loss);
        int lineNo = 0;
        foreach ((StockEntryItem item, decimal shortQty) in shortfalls)
        {
            Result<StockEntryItem> line = StockEntryItem.Create(
                loss.Id, ++lineNo, item.ProductId, shortQty, item.BatchId, false, null, null, item.UnitValue, null, null, item.UnitOfMeasureId);
            if (line.IsFailure)
            {
                return Result.Failure(line.Error);
            }

            db.StockEntryItems.Add(line.Value!);
        }

        return loss.Submit(s.EmployeeId, now);
    }
#pragma warning restore AMS0002
}
