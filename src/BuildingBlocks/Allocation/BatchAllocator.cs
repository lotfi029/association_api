namespace BuildingBlocks.Allocation;

/// <summary>
/// Inventory's design doc §5. Pure - <c>(availableBatches, requestedQuantity, asOfDate) →
/// AllocationResult</c>, no <c>DbContext</c>, no clock, no I/O. FEFO (first-expiry-first-out)
/// with an earliest-receipt tie-break, skipping batches already expired as of
/// <paramref name="asOfDate"/>, splitting across batches when one alone cannot cover the request,
/// and naming exactly what is short when nothing can. Deterministic and total: same input, same
/// output, no partial state - keeping the allocation DECISION out of the SQL statement (N4's own
/// conditional-decrement/upsert engine) is what makes this reviewable in isolation (design doc
/// §5's own framing).
/// <para>
/// <b>Explicit override</b> (<c>Inventory.Batches.OverrideAllocation</c>, N7) is not this class's
/// concern - a caller that bypasses FEFO to choose a specific batch directly never calls this
/// method at all for that line; the override lives entirely at the calling handler, which is why
/// nothing here has an "ignore FEFO" parameter.
/// </para>
/// <para>
/// <b>Kitchen (K0):</b> promoted from <c>Inventory.Domain.Batches</c> - a public, unchanged move
/// (namespace and accessibility only), so both Inventory's raw-material allocation and Kitchen's
/// share one FEFO implementation instead of two copies drifting apart, the same precedent as
/// <c>SharedKernel</c>'s <c>EgyptianNationalId</c> promotion. Verified byte-for-byte behaviourally
/// unchanged: PROGRESS.md's K0 entry re-walks N4's own seven-case allocator table and re-confirms
/// a live distribution's FEFO split, before and after the move. Meal batches (use-by is a
/// <c>DateTime</c> compared against "now", not a <c>DateOnly</c> expiry compared against a
/// calendar date) do NOT use this class - see Kitchen's own <c>MealBatchAllocator</c>.
/// </para>
/// </summary>
public static class BatchAllocator
{
    public static AllocationResult Allocate(IReadOnlyList<BatchAllocationCandidate> availableBatches, decimal requestedQuantity, DateOnly asOfDate)
    {
        if (requestedQuantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedQuantity), "Requested quantity must be positive.");
        }

        // Never-expiring batches (ExpiryDate null - e.g. ADR-INV-003's implicit "(none)" batch)
        // sort last among otherwise-tied dates via DateOnly.MaxValue as the ordering key, not as
        // a magic "far future" business date anywhere else in this method.
        List<BatchAllocationCandidate> eligible =
        [
            .. availableBatches
                .Where(b => b.ExpiryDate is null || b.ExpiryDate.Value >= asOfDate)
                .OrderBy(b => b.ExpiryDate ?? DateOnly.MaxValue)
                .ThenBy(b => b.ReceivedOn)
                .ThenBy(b => b.BatchId),
        ];

        List<BatchAllocationLine> lines = [];
        decimal remaining = requestedQuantity;

        foreach (BatchAllocationCandidate batch in eligible)
        {
            if (remaining <= 0)
            {
                break;
            }

            if (batch.AvailableQuantity <= 0)
            {
                continue;
            }

            decimal take = Math.Min(batch.AvailableQuantity, remaining);
            lines.Add(new BatchAllocationLine(batch.BatchId, take));
            remaining -= take;
        }

        return remaining <= 0
            ? AllocationResult.Sufficient(lines)
            : AllocationResult.Insufficient(lines, remaining);
    }
}
