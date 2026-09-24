using BuildingBlocks.Messaging;

namespace Inventory.Contracts.KitchenRequests;

/// <summary>K4. Inventory's own read of Kitchen's open material requests - the response shape is
/// Inventory-owned (only <c>Inventory.Contracts</c> types are public from this module's own
/// side), even though the data comes from <c>Kitchen.Contracts.IKitchenRequestReader</c>.</summary>
public sealed record OpenKitchenRequestLine(Guid ProductId, decimal RequestedQty, decimal IssuedQty);

public sealed record OpenKitchenRequestItem(
    Guid Id, string Number, Guid KitchenId, DateOnly NeededBy, string Status, IReadOnlyList<OpenKitchenRequestLine> Lines);

public sealed record OpenKitchenRequestPage(IReadOnlyList<OpenKitchenRequestItem> Items, int TotalCount);

public sealed record GetOpenKitchenRequestsQuery(Guid? KitchenId, int Page, int PageSize) : IQuery<OpenKitchenRequestPage>;
