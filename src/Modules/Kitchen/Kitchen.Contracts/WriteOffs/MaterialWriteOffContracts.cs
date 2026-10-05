using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.WriteOffs;

public sealed record MaterialWriteOffLineDetail(Guid Id, Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity);

public sealed record MaterialWriteOffSummary(Guid Id, string Number, Guid KitchenId, string Reason, string Status);

public sealed record MaterialWriteOffDetail(
    Guid Id, string Number, Guid KitchenId, string Reason, string Status, Guid? ConfirmedByEmployeeId,
    IReadOnlyList<MaterialWriteOffLineDetail> Lines);

public sealed record GetMaterialWriteOffsQuery(Guid? KitchenId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<MaterialWriteOffSummary>>;

public sealed record GetMaterialWriteOffQuery(Guid Id) : IQuery<MaterialWriteOffDetail>;

public sealed record CreateMaterialWriteOffCommand(Guid KitchenId, string Reason) : ICommand<Guid>;

/// <summary>Each line names one exact <c>KitchenStock</c> row (R6's own key:
/// <paramref name="ProductId"/>/<paramref name="SourceBatchId"/>/<paramref name="WarehouseId"/>).</summary>
public sealed record AddMaterialWriteOffLineCommand(Guid WriteOffId, Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity) : ICommand<Guid>;

public sealed record RemoveMaterialWriteOffLineCommand(Guid Id) : ICommand;

public sealed record ConfirmMaterialWriteOffCommand(Guid Id) : ICommand;

/// <summary>KFIX-1/F12. Draft-only - discarding a draft counts as editing it, so this is gated on
/// <c>Kitchen.MaterialWriteOffs.Create</c>, not a new permission (N8's own asymmetry - no
/// dedicated <c>.Update</c>/<c>.Cancel</c> permission exists for write-offs).</summary>
public sealed record CancelMaterialWriteOffCommand(Guid Id) : ICommand;
