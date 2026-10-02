using BuildingBlocks.Messaging;

namespace Inventory.Contracts.KitchenIssues;

public sealed record KitchenIssueItemDetail(Guid Id, Guid ProductId, Guid BatchId, decimal Quantity, bool IsBatchOverridden);

public sealed record KitchenIssueSummary(Guid Id, string Number, Guid WarehouseId, Guid KitchenId, Guid? RequestId, string Status, Guid IssuedByEmployeeId);

public sealed record KitchenIssueDetail(
    Guid Id, string Number, Guid WarehouseId, Guid KitchenId, Guid? RequestId, string Status, Guid IssuedByEmployeeId,
    string? CancelReason, IReadOnlyList<KitchenIssueItemDetail> Items);

public sealed record GetKitchenIssuesQuery(Guid? WarehouseId, Guid? KitchenId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<KitchenIssueSummary>>;

public sealed record GetKitchenIssueQuery(Guid Id) : IQuery<KitchenIssueDetail>;

/// <summary><paramref name="RequestId"/> is optional (D-KIT-10) - an urgent issue with no request
/// is allowed.</summary>
public sealed record CreateKitchenIssueCommand(Guid WarehouseId, Guid KitchenId, Guid? RequestId) : ICommand<Guid>;

/// <summary><paramref name="OverrideBatchId"/> requires <c>Inventory.Batches.OverrideAllocation</c> -
/// when set, FEFO is bypassed entirely and the line draws from exactly that batch.</summary>
public sealed record AddKitchenIssueItemCommand(Guid IssueId, Guid ProductId, decimal Quantity, Guid? OverrideBatchId) : ICommand<IReadOnlyList<Guid>>;

public sealed record RemoveKitchenIssueItemCommand(Guid Id) : ICommand;

public sealed record ConfirmKitchenIssueCommand(Guid Id) : ICommand;

public sealed record CancelKitchenIssueCommand(Guid Id, string Reason) : ICommand;
