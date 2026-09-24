namespace Kitchen.Domain.Meals;

/// <summary>
/// K0's own corrections section: meals cannot reuse <c>BuildingBlocks.Allocation.BatchAllocator</c>
/// - a meal batch's own use-by is a <c>DateTime</c> compared against the current instant, not a
/// <c>DateOnly</c> expiry compared against a calendar date the way a raw-material batch is. Pure -
/// <c>(availableBatches, requestedQty, now) → MealAllocationResult</c>, no <c>DbContext</c>, no
/// clock, no I/O - mirroring <c>BatchAllocator</c>'s own shape and guarantees exactly, just with a
/// different eligibility test and tie-break: filter <c>UseByUtc &gt; now</c>, then order by
/// <c>UseByUtc</c>, <c>ProducedAtUtc</c>, <c>MealBatchId</c>.
/// </summary>
internal static class MealBatchAllocator
{
    public static MealAllocationResult Allocate(IReadOnlyList<MealBatchCandidate> availableBatches, decimal requestedQty, DateTime now)
    {
        if (requestedQty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedQty), "Requested quantity must be positive.");
        }

        List<MealBatchCandidate> eligible =
        [
            .. availableBatches
                .Where(b => b.UseByUtc > now)
                .OrderBy(b => b.UseByUtc)
                .ThenBy(b => b.ProducedAtUtc)
                .ThenBy(b => b.MealBatchId),
        ];

        List<MealAllocationLine> lines = [];
        decimal remaining = requestedQty;

        foreach (MealBatchCandidate batch in eligible)
        {
            if (remaining <= 0)
            {
                break;
            }

            if (batch.RemainingQty <= 0)
            {
                continue;
            }

            decimal take = Math.Min(batch.RemainingQty, remaining);
            lines.Add(new MealAllocationLine(batch.MealBatchId, take));
            remaining -= take;
        }

        return remaining <= 0
            ? MealAllocationResult.Sufficient(lines)
            : MealAllocationResult.Insufficient(lines, remaining);
    }
}

internal sealed record MealBatchCandidate(Guid MealBatchId, DateTime UseByUtc, DateTime ProducedAtUtc, decimal RemainingQty);

internal sealed record MealAllocationLine(Guid MealBatchId, decimal Qty);

internal sealed record MealAllocationResult(bool IsSufficient, IReadOnlyList<MealAllocationLine> Lines, decimal ShortfallQuantity)
{
    public static MealAllocationResult Sufficient(IReadOnlyList<MealAllocationLine> lines) => new(true, lines, 0);

    public static MealAllocationResult Insufficient(IReadOnlyList<MealAllocationLine> partialLines, decimal shortfall) =>
        new(false, partialLines, shortfall);
}
