using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Inventory.Contracts.KitchenRequests;

/// <summary>K4. Inventory's own read of Kitchen's open material requests - the response shape is
/// Inventory-owned (only <c>Inventory.Contracts</c> types are public from this module's own
/// side), even though the data comes from <c>Kitchen.Contracts.IKitchenRequestReader</c>.</summary>
public sealed record OpenKitchenRequestLine(Guid ProductId, decimal RequestedQty, decimal IssuedQty);

/// <summary>KXF-4 (N2): <see cref="Purpose"/> and <see cref="Extra"/> are set only on a kitchen extra's request and
/// omitted from the JSON otherwise.</summary>
public sealed record OpenKitchenRequestItem(
    Guid Id, string Number, Guid KitchenId, DateOnly NeededBy, string Status, IReadOnlyList<OpenKitchenRequestLine> Lines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Purpose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] OpenKitchenRequestExtra? Extra = null);

/// <summary>KXF-4 (N2): the kitchen extra the request was raised for (Inventory's own copy of Kitchen's shape).</summary>
public sealed record OpenKitchenRequestExtra(string Number, string MealNameAr, string ReasonCategory, string ReasonText);

public sealed record OpenKitchenRequestPage(IReadOnlyList<OpenKitchenRequestItem> Items, int TotalCount);

public sealed record GetOpenKitchenRequestsQuery(Guid? KitchenId, int Page, int PageSize) : IQuery<OpenKitchenRequestPage>;

/// <summary>KXF-6 (P7): one request by id, any status except Draft (Submitted, PartiallyIssued, Issued, Rejected, Cancelled,
/// Closed), in the list's own <see cref="OpenKitchenRequestItem"/> shape - so an issue or a history link opens a finished
/// request and the «إضافي» pill survives a full issue. Org-wide, the same scope as the list.</summary>
public sealed record GetKitchenRequestQuery(Guid Id) : IQuery<OpenKitchenRequestItem>;
