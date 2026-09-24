namespace BuildingBlocks.Allocation;

/// <summary>One batch <see cref="BatchAllocator"/> may draw from - the caller's own read of
/// current stock, joined with the batch's own expiry/receipt-date columns. Pure input; no
/// <c>DbContext</c> reference lives here.</summary>
public sealed record BatchAllocationCandidate(Guid BatchId, DateOnly? ExpiryDate, DateOnly ReceivedOn, decimal AvailableQuantity);
