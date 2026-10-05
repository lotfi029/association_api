using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Returns;

public sealed record MaterialReturnLineDetail(Guid Id, Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity);

public sealed record MaterialReturnSummary(Guid Id, string Number, Guid KitchenId, string Status);

public sealed record MaterialReturnDetail(Guid Id, string Number, Guid KitchenId, string Status, IReadOnlyList<MaterialReturnLineDetail> Lines);

public sealed record GetMaterialReturnsQuery(Guid? KitchenId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<MaterialReturnSummary>>;

public sealed record GetMaterialReturnQuery(Guid Id) : IQuery<MaterialReturnDetail>;

public sealed record CreateMaterialReturnCommand(Guid KitchenId) : ICommand<Guid>;

/// <summary>Each line names one exact <c>KitchenStock</c> row (R6's own key:
/// <paramref name="ProductId"/>/<paramref name="SourceBatchId"/>/<paramref name="WarehouseId"/>) -
/// that row's own <c>Quantity</c> is the cap.</summary>
public sealed record AddMaterialReturnLineCommand(Guid ReturnId, Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity) : ICommand<Guid>;

public sealed record RemoveMaterialReturnLineCommand(Guid Id) : ICommand;

public sealed record ConfirmMaterialReturnCommand(Guid Id) : ICommand;

public sealed record CancelMaterialReturnCommand(Guid Id) : ICommand;
