using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Distribution;

public sealed record DistributionItemDetail(Guid Id, Guid ProductId, Guid BatchId, decimal Quantity, Guid? NeedId);

public sealed record DistributionSummary(
    Guid Id, string DistributionNumber, Guid BeneficiaryId, Guid WarehouseId, DateOnly DistributionDate,
    string Status, Guid IssuedByEmployeeId, bool HasProof, string? Notes);

/// <summary><see cref="RequiresProof"/> added last (B1.2-3, additive) - the live
/// <c>Inventory.RequireDistributionProof</c> setting value at read time, so the client can warn
/// before confirming a Draft with no proof attached.</summary>
public sealed record DistributionDetail(
    Guid Id, string DistributionNumber, Guid BeneficiaryId, Guid WarehouseId, DateOnly DistributionDate,
    string Status, Guid IssuedByEmployeeId, Guid? ProofFileId, string? EntitlementOverrideReason, string? CancelReason,
    string? Notes, IReadOnlyList<DistributionItemDetail> Items, bool RequiresProof);

public sealed record GetDistributionsQuery(Guid? WarehouseId, Guid? SupplierId, Guid? BeneficiaryId, string? Status) : IQuery<IReadOnlyList<DistributionSummary>>;

public sealed record GetDistributionQuery(Guid Id) : IQuery<DistributionDetail>;

/// <summary>FR-DST-011: a beneficiary's complete, permanent history - readable even when they are
/// Inactive (BR-INV-016). Unscoped by warehouse deliberately - a beneficiary's history spans every
/// warehouse that ever served them, not just the caller's own kept ones.</summary>
public sealed record GetBeneficiaryDistributionHistoryQuery(Guid BeneficiaryId) : IQuery<IReadOnlyList<DistributionSummary>>;

public sealed record CreateDistributionCommand(Guid BeneficiaryId, Guid WarehouseId, DateOnly DistributionDate, string? Notes) : ICommand<Guid>;

public sealed record UpdateDistributionHeaderCommand(Guid Id, Guid BeneficiaryId, Guid WarehouseId, DateOnly DistributionDate, string? Notes) : ICommand;

/// <summary><paramref name="OverrideBatchId"/> requires <c>Inventory.Batches.OverrideAllocation</c> -
/// when set, FEFO is bypassed entirely and the line draws from exactly that batch.</summary>
public sealed record AddDistributionItemCommand(Guid DistributionId, Guid ProductId, decimal Quantity, Guid? NeedId, Guid? OverrideBatchId) : ICommand<IReadOnlyList<Guid>>;

public sealed record RemoveDistributionItemCommand(Guid Id) : ICommand;

/// <summary><paramref name="EntitlementOverrideReason"/> is required only when FR-DST-007's guard
/// would otherwise reject - supplying it when unneeded has no effect.</summary>
public sealed record ConfirmDistributionCommand(Guid Id, string? EntitlementOverrideReason) : ICommand;

public sealed record CancelDistributionCommand(Guid Id, string Reason) : ICommand;

public sealed record UploadDistributionProofCommand(Guid DistributionId, byte[] Content, string OriginalFileName) : ICommand<Guid>;

public sealed record RemoveDistributionProofCommand(Guid DistributionId) : ICommand;
