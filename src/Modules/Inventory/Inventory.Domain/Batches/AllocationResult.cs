namespace Inventory.Domain.Batches;

/// <summary>
/// <see cref="BatchAllocator"/>'s own result - either every unit of the request was allocated
/// (<see cref="IsSufficient"/>, <see cref="ShortfallQuantity"/> zero), or it wasn't
/// (<see cref="Lines"/> holds whatever partial allocation was possible before batches ran out,
/// <see cref="ShortfallQuantity"/> names exactly how much is still missing). Never partially
/// applied by the allocator itself - it decides, the caller applies, and an insufficient result
/// is the caller's signal to apply nothing and fail the whole operation.
/// </summary>
internal sealed record AllocationResult(bool IsSufficient, IReadOnlyList<BatchAllocationLine> Lines, decimal ShortfallQuantity)
{
    public static AllocationResult Sufficient(IReadOnlyList<BatchAllocationLine> lines) => new(true, lines, 0);

    public static AllocationResult Insufficient(IReadOnlyList<BatchAllocationLine> partialLines, decimal shortfall) =>
        new(false, partialLines, shortfall);
}
