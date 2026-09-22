using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Adjustments;

public sealed record AdjustmentItemDetail(Guid Id, Guid ProductId, Guid BatchId, decimal SystemQuantity, decimal CountedQuantity);

public sealed record AdjustmentSummary(
    Guid Id, string AdjustmentNumber, Guid WarehouseId, DateOnly AdjustmentDate, string Status,
    string Reason, string? ReasonText, Guid CreatedByEmployeeId, Guid? ConfirmedByEmployeeId);

public sealed record AdjustmentDetail(
    Guid Id, string AdjustmentNumber, Guid WarehouseId, DateOnly AdjustmentDate, string Status,
    string Reason, string? ReasonText, Guid CreatedByEmployeeId, Guid? ConfirmedByEmployeeId,
    IReadOnlyList<AdjustmentItemDetail> Items);

public sealed record GetAdjustmentsQuery(Guid? WarehouseId, Guid? SupplierId, string? Status) : IQuery<IReadOnlyList<AdjustmentSummary>>;

public sealed record GetAdjustmentQuery(Guid Id) : IQuery<AdjustmentDetail>;

public sealed record CreateAdjustmentCommand(Guid WarehouseId, DateOnly AdjustmentDate, string Reason, string? ReasonText) : ICommand<Guid>;

/// <summary><paramref name="CountedQuantity"/> is what the physical count found - the system's
/// own current quantity for <c>(ProductId, WarehouseId, BatchId)</c> is captured automatically as
/// <c>SystemQuantity</c>, never supplied by the caller.</summary>
public sealed record AddAdjustmentItemCommand(Guid AdjustmentId, Guid ProductId, Guid BatchId, decimal CountedQuantity) : ICommand<Guid>;

public sealed record RemoveAdjustmentItemCommand(Guid Id) : ICommand;

public sealed record ConfirmAdjustmentCommand(Guid Id) : ICommand;
