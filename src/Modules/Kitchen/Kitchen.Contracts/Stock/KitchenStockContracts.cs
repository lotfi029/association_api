using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Stock;

public sealed record KitchenStockItem(
    Guid KitchenId, Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity, string? BatchNumber, DateOnly? ExpiryDate, bool IsExpired);

/// <summary>K2's own minimal slice, matching N2's own precedent exactly - proves
/// <c>ApplyKitchenScope</c> against a real HTTP round trip. The full stock query surface (filters,
/// paging) is K10's job, the same way N9 was Inventory's.</summary>
public sealed record GetKitchenStockQuery(Guid? KitchenId) : IQuery<IReadOnlyList<KitchenStockItem>>;
