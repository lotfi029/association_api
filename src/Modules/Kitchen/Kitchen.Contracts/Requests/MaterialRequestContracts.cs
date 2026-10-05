using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Requests;

public sealed record MaterialRequestSummary(Guid Id, string Number, Guid KitchenId, DateOnly NeededBy, string Status);

public sealed record MaterialRequestLineItem(Guid Id, Guid ProductId, decimal RequestedQty, decimal IssuedQty);

public sealed record MaterialRequestDetail(
    Guid Id, string Number, Guid KitchenId, DateOnly NeededBy, string Status, string? RejectReason, Guid? SourcePlanId,
    IReadOnlyList<MaterialRequestLineItem> Lines);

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
