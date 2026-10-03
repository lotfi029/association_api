using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Distribution;

public sealed record DistributionItemDetail(Guid Id, Guid ProductId, Guid BatchId, decimal Quantity, Guid? NeedId);

/// <summary>DS-A (A4): <see cref="Source"/> (<c>Any</c>/<c>Supplier</c>/<c>Association</c>) and
/// <see cref="SourceSupplierId"/> appended.</summary>
public sealed record DistributionSummary(
    Guid Id, string DistributionNumber, Guid BeneficiaryId, Guid WarehouseId, DateOnly DistributionDate,
    string Status, Guid IssuedByEmployeeId, bool HasProof, string? Notes, string Source = "Any", Guid? SourceSupplierId = null);

/// <summary><see cref="RequiresProof"/> added last (B1.2-3, additive) - the live
/// <c>Inventory.RequireDistributionProof</c> setting value at read time, so the client can warn
/// before confirming a Draft with no proof attached.</summary>
public sealed record DistributionDetail(
    Guid Id, string DistributionNumber, Guid BeneficiaryId, Guid WarehouseId, DateOnly DistributionDate,
    string Status, Guid IssuedByEmployeeId, Guid? ProofFileId, string? EntitlementOverrideReason, string? CancelReason,
    string? Notes, IReadOnlyList<DistributionItemDetail> Items, bool RequiresProof, string Source = "Any", Guid? SourceSupplierId = null);

public sealed record GetDistributionsQuery(Guid? WarehouseId, Guid? SupplierId, Guid? BeneficiaryId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<DistributionSummary>>;

public sealed record GetDistributionQuery(Guid Id) : IQuery<DistributionDetail>;

/// <summary>FR-DST-011: a beneficiary's complete, permanent history - readable even when they are
/// Inactive (BR-INV-016). Unscoped by warehouse deliberately - a beneficiary's history spans every
/// warehouse that ever served them, not just the caller's own kept ones.</summary>
public sealed record GetBeneficiaryDistributionHistoryQuery(Guid BeneficiaryId, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<DistributionSummary>>;

/// <summary>DS-A (A4): <paramref name="Source"/> defaults to <c>Any</c> (today's FEFO across every
/// source); <c>Supplier</c> requires <paramref name="SupplierId"/>, <c>Any</c>/<c>Association</c> forbid it.</summary>
public sealed record CreateDistributionCommand(
    Guid BeneficiaryId, Guid WarehouseId, DateOnly DistributionDate, string? Notes, string? Source = "Any", Guid? SupplierId = null) : ICommand<Guid>;

/// <summary>DS-A (A11): a warehouse or source change on a Draft that already has lines re-allocates
/// its non-overridden lines immediately, in the same transaction.</summary>
public sealed record UpdateDistributionHeaderCommand(
    Guid Id, Guid BeneficiaryId, Guid WarehouseId, DateOnly DistributionDate, string? Notes, string? Source = "Any", Guid? SupplierId = null) : ICommand;

/// <summary>DS-A (A5): one stock source with stock in the warehouse. <see cref="SupplierType"/> is the
/// Suppliers module's type name; null for the association's own (unattributed) stock.</summary>
public sealed record DistributionSourceItem(
    string Source, Guid? SupplierId, string NameAr, string? SupplierType, decimal AvailableQuantity, int ProductCount);

/// <summary>DS-A (A5): suppliers first by name, the association's unattributed stock last; only
/// sources with stock above zero in <paramref name="WarehouseId"/>.</summary>
public sealed record GetDistributionSourcesQuery(Guid WarehouseId) : IQuery<IReadOnlyList<DistributionSourceItem>>;

/// <summary>DS-A (A6): one batch row the source allows, FEFO-ordered.</summary>
public sealed record AvailableStockRow(Guid ProductId, Guid BatchId, string BatchNumber, DateOnly? ExpiryDate, decimal Quantity);

public sealed record GetDistributionAvailableStockQuery(Guid WarehouseId, string? Source, Guid? SupplierId, Guid? ProductId)
    : IQuery<IReadOnlyList<AvailableStockRow>>;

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
