using BuildingBlocks.Allocation;
using Inventory.Contracts;
using Inventory.Domain.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

/// <summary>
/// DS-A (A11): confirm's INV-FIX-7/R2 re-allocation block, extracted unchanged so the header-change
/// path reuses it instead of a second copy. For every non-overridden line it re-runs FEFO against
/// CURRENT stock in the distribution's warehouse, grouped by PRODUCT (not (Product, Need)): two needs
/// for the same product must not both be handed the same earliest batch. The allocation is split back
/// across the original needs in encounter order, so each need keeps its exact quantity. An overridden
/// line (<c>Inventory.Batches.OverrideAllocation</c>) is left as the caller chose it, but its own
/// consumption is subtracted from its batch first.
/// <para>
/// DS additions: candidates pass through <see cref="DistributionSourceFilter"/>; an overridden line
/// whose batch is not from the source → <c>Distribution.OverrideBatchNotFromSource</c>; not enough from
/// a non-<c>Any</c> source → <c>Distribution.InsufficientStockFromSource</c> (an <c>Any</c> source keeps
/// the existing parameterized <c>InsufficientStockForReallocation</c>). On failure nothing is saved -
/// the caller returns the failure and <c>DomainEventDispatchDecorator</c> rolls back.
/// </para>
/// <paramref name="items"/> is updated in place to the reallocated set. The stock read goes through
/// <c>ApplyWarehouseScope</c>; every caller has already passed the writable scope check.
/// </summary>
internal static class DistributionReallocator
{
    public static async Task<Result> ReallocateAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, Domain.Distribution.Distribution distribution,
        List<DistributionItem> items, DateOnly asOf, CancellationToken ct)
    {
        Guid[] overriddenBatchIds = [.. items.Where(i => i.IsBatchOverridden).Select(i => i.BatchId).Distinct()];
        if (overriddenBatchIds.Length > 0 && distribution.Source != DistributionSource.Any)
        {
            List<Guid?> overriddenSuppliers = await db.ProductBatches
                .Where(b => overriddenBatchIds.Contains(b.Id))
                .Select(b => b.SupplierId)
                .ToListAsync(ct);
            if (overriddenSuppliers.Any(s => !DistributionSourceFilter.Matches(s, distribution.Source, distribution.SourceSupplierId)))
            {
                return Result.Failure(DistributionErrors.OverrideBatchNotFromSource);
            }
        }

        foreach (IGrouping<Guid, DistributionItem> productGroup in items.Where(i => !i.IsBatchOverridden).GroupBy(i => i.ProductId).ToList())
        {
            Guid productId = productGroup.Key;

            // Encounter order preserves which need gets filled first when the FEFO split has to
            // divide a single batch across more than one need.
            List<(Guid? NeedId, decimal Quantity)> needTotals =
                [.. productGroup.GroupBy(i => i.NeedId).Select(g => (NeedId: g.Key, Quantity: g.Sum(i => i.Quantity)))];
            decimal requestedTotal = needTotals.Sum(n => n.Quantity);

            List<BatchAllocationCandidate> candidates = await db.Stock.ApplyWarehouseScope(warehouseContext)
                .Where(s => s.ProductId == productId && s.WarehouseId == distribution.WarehouseId && s.Quantity > 0)
                .Join(DistributionSourceFilter.Apply(db.ProductBatches, distribution), s => s.BatchId, b => b.Id,
                    (s, b) => new BatchAllocationCandidate(b.Id, b.ExpiryDate, DateOnly.FromDateTime(b.CreatedAtUtc), s.Quantity))
                .ToListAsync(ct);

            var overriddenConsumption = items
                .Where(i => i.IsBatchOverridden && i.ProductId == productId)
                .GroupBy(i => i.BatchId)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));

            List<BatchAllocationCandidate> adjustedCandidates =
                [.. candidates.Select(c => overriddenConsumption.TryGetValue(c.BatchId, out decimal consumed)
                    ? c with { AvailableQuantity = c.AvailableQuantity - consumed }
                    : c)];

            AllocationResult allocation = BatchAllocator.Allocate(adjustedCandidates, requestedTotal, asOf);
            if (!allocation.IsSufficient)
            {
                return Result.Failure(distribution.Source == DistributionSource.Any
                    ? DistributionErrors.InsufficientStockForReallocation(productId, allocation.ShortfallQuantity)
                    : DistributionErrors.InsufficientStockFromSource);
            }

            // Split the allocation's own FEFO-ordered lines back across the original needs, filling
            // each need's total in encounter order.
            List<(Guid BatchId, decimal Remaining)> pool = [.. allocation.Lines.Select(l => (l.BatchId, l.Quantity))];
            int poolIndex = 0;
            List<DistributionItem> reallocated = [];
            foreach ((Guid? needId, decimal neededQuantity) in needTotals)
            {
                decimal remaining = neededQuantity;
                while (remaining > 0)
                {
                    while (poolIndex < pool.Count && pool[poolIndex].Remaining <= 0)
                    {
                        poolIndex++;
                    }

                    (Guid batchId, decimal available) = pool[poolIndex];
                    decimal take = Math.Min(available, remaining);
                    reallocated.Add(DistributionItem.Create(distribution.Id, productId, batchId, take, needId));
                    pool[poolIndex] = (batchId, available - take);
                    remaining -= take;
                }
            }

            db.DistributionItems.RemoveRange(productGroup);
            db.DistributionItems.AddRange(reallocated);

            items.RemoveAll(i => productGroup.Contains(i));
            items.AddRange(reallocated);
        }

        return Result.Success();
    }
}
