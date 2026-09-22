namespace Inventory.Domain.Batches;

/// <summary>One line of a <see cref="BatchAllocator"/> decision - draw <see cref="Quantity"/>
/// from <see cref="BatchId"/>. The caller applies each line as its own conditional stock
/// decrement (N4's engine) and its own stock-transaction row.</summary>
internal sealed record BatchAllocationLine(Guid BatchId, decimal Quantity);
