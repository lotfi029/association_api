using Kitchen.Domain.Errors;
using SharedKernel;
namespace Kitchen.Domain.Meals;

/// <summary>
/// The meal FEFO (MD-5): pure - <c>(availableBatches, requestedQty, now) → MealAllocationResult</c>, no <c>DbContext</c>, no clock,
/// no I/O. Deterministic, total, never partially applied: filter <c>UseByUtc &gt; now</c>, then order by <c>UseByUtc</c>,
/// <c>ProducedAtUtc</c>, <c>MealBatchId</c>. (The raw-material <c>BatchAllocator</c> it was modelled on was deleted in KV2-K11 -
/// V3 has no raw-material batches.)
/// </summary>
internal static class MealBatchAllocator
{
    public static Result<MealAllocationResult> Allocate(IReadOnlyList<MealBatchCandidate> availableBatches, decimal requestedQty, DateTime now)
    {
        if (requestedQty <= 0)
        {
            return DomainErrors.ValueOutOfRange;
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
