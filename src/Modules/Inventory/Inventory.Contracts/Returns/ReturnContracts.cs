using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Returns;

public sealed record ReturnItemDetail(Guid Id, Guid ProductId, Guid BatchId, decimal Quantity);

public sealed record ReturnSummary(
    Guid Id, string ReturnNumber, string Direction, Guid? BeneficiaryId, Guid? SupplierId, Guid WarehouseId,
    DateOnly ReturnDate, string Status, string Reason, string? Notes);

public sealed record ReturnDetail(
    Guid Id, string ReturnNumber, string Direction, Guid? BeneficiaryId, Guid? SupplierId, Guid WarehouseId,
    DateOnly ReturnDate, string Status, string Reason, Guid PerformedByEmployeeId, Guid? SourceDistributionId,
    Guid? ConfirmedByEmployeeId, Guid? CancelledByEmployeeId, string? CancelReason, string? Notes,
    IReadOnlyList<ReturnItemDetail> Items);

public sealed record GetReturnsQuery(Guid? WarehouseId, Guid? SupplierId, string? Status, string? Kind = null, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<ReturnSummary>>;

public sealed record GetReturnQuery(Guid Id) : IQuery<ReturnDetail>;

public sealed record CreateReturnCommand(
    string Direction, Guid? BeneficiaryId, Guid? SupplierId, Guid WarehouseId, DateOnly ReturnDate,
    string Reason, Guid? SourceDistributionId, string? Notes) : ICommand<Guid>;

/// <summary><paramref name="BatchId"/> is optional - a FromBeneficiary return defaults to the
/// batch the source distribution actually issued (FR-RET-002) where known; a ToSupplier return
/// allocates FEFO against current stock unless an explicit batch is given.</summary>
public sealed record AddReturnItemCommand(Guid ReturnId, Guid ProductId, decimal Quantity, Guid? BatchId) : ICommand<IReadOnlyList<Guid>>;

public sealed record RemoveReturnItemCommand(Guid Id) : ICommand;

public sealed record ConfirmReturnCommand(Guid Id) : ICommand;

public sealed record CancelReturnCommand(Guid Id, string Reason) : ICommand;
