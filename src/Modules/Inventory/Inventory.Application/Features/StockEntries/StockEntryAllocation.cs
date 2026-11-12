using BuildingBlocks.Allocation;
using Inventory.Contracts;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.StockEntries;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.StockEntries;

/// <summary>
/// INV2 §2.5: submit-time batch choice for an Issue or a Transfer, generalised from <c>DistributionReallocator</c>
/// (INV-FIX-7/R2, DS-A A10, FIX-3 C2) and ConfirmKitchenIssue's inline copy. Non-overridden lines are grouped by PRODUCT
/// (never per line - two lines of one product must not draw the same batch twice), FEFO runs once per product over the
/// warehouse's current stock (minus what overridden lines take), and each user line is then replaced by one row per
/// batch, all keeping its <see cref="StockEntryItem.LineNo"/>. Overridden lines keep their batch, re-checked here: in the
/// warehouse, not expired, enough of it. Every Stock read goes through <c>ApplyWarehouseScope</c> (the caller already
/// passed the write gate on this warehouse).
/// </summary>
internal static class StockEntryAllocation
{
    /// <summary>The batches FEFO may draw from: DS-A's source filter on Issue/Family, the supplier's own batches on a
    /// supplier return (INV-FIX-2/C5(a)), anything otherwise.</summary>
    public static IQueryable<ProductBatch> Candidates(InventoryDbContext db, StockEntry entry) =>
        Candidates(db, entry.Purpose, entry.StockSource, entry.StockSourceSupplierId, entry.SupplierId);

    public static IQueryable<ProductBatch> Candidates(
        InventoryDbContext db, StockEntryPurpose purpose, DistributionSource? source, Guid? sourceSupplierId, Guid? supplierId) => purpose switch
        {
            StockEntryPurpose.Family when source is { } s => DistributionSourceFilter.Apply(db.ProductBatches, s, sourceSupplierId),
            StockEntryPurpose.SupplierReturn => db.ProductBatches.Where(b => b.SupplierId == supplierId),
            _ => db.ProductBatches,
        };

    /// <summary>The FEFO cut-off: today for every issue and transfer (RVF: a family issue used its posting date, which let a
    /// back-dated issue hand out a batch expired since), and no cut-off for a Loss - expired goods are exactly what a loss
    /// writes off (P8).</summary>
    public static DateOnly AsOf(StockEntry entry, DateOnly today) => AsOf(entry.Purpose, today);

    public static DateOnly AsOf(StockEntryPurpose purpose, DateOnly today) => purpose switch
    {
        // RVF (owner answer 1): a back-dated family issue never takes a batch expired as of TODAY - K0 / FIX-3 C1, and the
        // preview and the source pickers already use today. The posting date stays the document's own date.
        StockEntryPurpose.Loss => DateOnly.MinValue,
        _ => today,
    };

    public static async Task<Result> AllocateAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, StockEntry entry, List<StockEntryItem> items, DateOnly asOf, CancellationToken ct)
    {
        Guid warehouseId = entry.SourceWarehouseId!.Value;
        bool anySource = entry.Purpose != StockEntryPurpose.Family || entry.StockSource is null or DistributionSource.Any;

        // Overridden lines: the chosen batch is in this warehouse, not expired (a Loss may take an expired one), and holds
        // enough for every line naming it (FIX-3 C2).
        Guid[] overriddenBatchIds = [.. items.Where(i => i.IsBatchOverridden).Select(i => i.BatchId!.Value).Distinct()];
        if (overriddenBatchIds.Length > 0)
        {
            var held = await db.Stock.ApplyWarehouseScope(warehouseContext)
                .Where(st => st.WarehouseId == warehouseId && overriddenBatchIds.Contains(st.BatchId))
                .Join(db.ProductBatches, st => st.BatchId, b => b.Id, (st, b) => new { st.BatchId, st.Quantity, b.ExpiryDate })
                .ToListAsync(ct);
            foreach (IGrouping<Guid, StockEntryItem> overridden in items.Where(i => i.IsBatchOverridden).GroupBy(i => i.BatchId!.Value))
            {
                var there = held.Where(h => h.BatchId == overridden.Key).ToList();
                // Old ReturnItems (ToSupplier): an explicit batch only has to be that supplier's - expired goods go back to it.
                DateOnly overrideAsOf = entry.Purpose == StockEntryPurpose.SupplierReturn ? DateOnly.MinValue : asOf;
                if (there.Count == 0 || there.Any(h => h.ExpiryDate is { } e && e < overrideAsOf))
                {
                    return Result.Failure(StockEntryErrors.OverrideBatchNotInWarehouse);
                }

                if (there.Sum(h => h.Quantity) < overridden.Sum(i => i.Quantity))
                {
                    return Result.Failure(StockEntryErrors.OverrideBatchInsufficient);
                }
            }
        }

        // UOM: FEFO per (product, unit) - a line only ever draws batches of its own unit.
        foreach (IGrouping<(Guid ProductId, Guid? UnitId), StockEntryItem> product in items.Where(i => !i.IsBatchOverridden)
                     .GroupBy(i => (i.ProductId, i.UnitOfMeasureId)).ToList())
        {
            Guid productId = product.Key.ProductId;
            Guid? unitId = product.Key.UnitId;
            List<BatchAllocationCandidate> candidates = await db.Stock.ApplyWarehouseScope(warehouseContext)
                .Where(st => st.ProductId == productId && st.WarehouseId == warehouseId && st.Quantity > 0)
                .Join(Candidates(db, entry).Where(b => b.UnitOfMeasureId == unitId), st => st.BatchId, b => b.Id,
                    (st, b) => new BatchAllocationCandidate(b.Id, b.ExpiryDate, DateOnly.FromDateTime(b.CreatedAtUtc), st.Quantity))
                .ToListAsync(ct);

            var consumedByOverrides = items.Where(i => i.IsBatchOverridden && i.ProductId == productId)
                .GroupBy(i => i.BatchId!.Value).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
            List<BatchAllocationCandidate> adjusted = [.. candidates.Select(c => consumedByOverrides.TryGetValue(c.BatchId, out decimal used)
                ? c with { AvailableQuantity = c.AvailableQuantity - used } : c)];

            AllocationResult allocation = BatchAllocator.Allocate(adjusted, product.Sum(i => i.Quantity), asOf);
            if (!allocation.IsSufficient)
            {
                return Result.Failure(anySource ? StockEntryErrors.InsufficientStock : StockEntryErrors.InsufficientStockFromSource);
            }

            // Walk the product's lines in LineNo order, taking from the FEFO rows in order.
            Queue<(Guid BatchId, decimal Quantity)> rows = new(allocation.Lines.Select(l => (l.BatchId, l.Quantity)));
            foreach (StockEntryItem line in product.OrderBy(i => i.LineNo).ToList())
            {
                decimal needed = line.Quantity;
                bool first = true;
                while (needed > 0)
                {
                    (Guid batchId, decimal available) = rows.Dequeue();
                    decimal take = Math.Min(available, needed);
                    if (available > take)
                    {
                        rows = new Queue<(Guid, decimal)>(new[] { (batchId, available - take) }.Concat(rows));
                    }

                    if (first)
                    {
                        Result narrowed = line.Narrow(batchId, take);
                        if (narrowed.IsFailure)
                        {
                            return narrowed;
                        }

                        first = false;
                    }
                    else
                    {
                        Result<StockEntryItem> split = line.SplitInto(batchId, take);
                        if (split.IsFailure)
                        {
                            return Result.Failure(split.Error);
                        }

                        db.StockEntryItems.Add(split.Value!);
                        items.Add(split.Value!);
                    }

                    needed -= take;
                }
            }
        }

        return Result.Success();
    }
}
