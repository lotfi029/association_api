using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Requests;

/// <summary>KXF-4 (N2): <see cref="Purpose"/> and <see cref="Extra"/> are set only on an extra's request (purpose
/// <c>Extra</c>) and omitted from the JSON otherwise, so every other request reads exactly as before.</summary>
public sealed record MaterialRequestSummary(
    Guid Id, string Number, Guid KitchenId, DateOnly NeededBy, string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Purpose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MaterialRequestExtraInfo? Extra = null);

/// <summary>KXF-4 (N2): the extra a request was raised for - its <c>KXR_</c> number, the order's meal, and the reason
/// (<see cref="ReasonCategory"/> is the enum name).</summary>
public sealed record MaterialRequestExtraInfo(string Number, string MealNameAr, string ReasonCategory, string ReasonText);

public sealed record MaterialRequestLineItem(Guid Id, Guid ProductId, decimal RequestedQty, decimal IssuedQty);

public sealed record MaterialRequestDetail(
    Guid Id, string Number, Guid KitchenId, DateOnly NeededBy, string Status, string? RejectReason, Guid? SourcePlanId,
    IReadOnlyList<MaterialRequestLineItem> Lines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Purpose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MaterialRequestExtraInfo? Extra = null);

public sealed record GetMaterialRequestsQuery(Guid? KitchenId, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<MaterialRequestSummary>>;

public sealed record GetMaterialRequestQuery(Guid Id) : IQuery<MaterialRequestDetail>;

public sealed record CreateMaterialRequestCommand(Guid KitchenId, DateOnly NeededBy) : ICommand<Guid>;

public sealed record AddMaterialRequestLineCommand(Guid RequestId, Guid ProductId, decimal RequestedQty) : ICommand<Guid>;

public sealed record RemoveMaterialRequestLineCommand(Guid LineId) : ICommand;

public sealed record SubmitMaterialRequestCommand(Guid Id) : ICommand;

public sealed record CancelMaterialRequestCommand(Guid Id) : ICommand;

public sealed record CloseMaterialRequestCommand(Guid Id) : ICommand;

/// <summary>K0 disagreement 7: an Inventory-staff action - unscoped by kitchen.</summary>
public sealed record RejectMaterialRequestCommand(Guid Id, string Reason) : ICommand;
