using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Adjustments;

/// <summary><paramref name="BatchId"/> is null for an untracked product's line (INV-FIX-2/C5(b)) -
/// that line counts the whole product, not one batch.</summary>
public sealed record AdjustmentItemDetail(Guid Id, Guid ProductId, Guid? BatchId, decimal SystemQuantity, decimal CountedQuantity);

public sealed record AdjustmentSummary(
    Guid Id, string AdjustmentNumber, Guid WarehouseId, DateOnly AdjustmentDate, string Status,
    string Reason, string? ReasonText, Guid CreatedByEmployeeId, Guid? ConfirmedByEmployeeId);

public sealed record AdjustmentDetail(
    Guid Id, string AdjustmentNumber, Guid WarehouseId, DateOnly AdjustmentDate, string Status,
    string Reason, string? ReasonText, Guid CreatedByEmployeeId, Guid? ConfirmedByEmployeeId,
    IReadOnlyList<AdjustmentItemDetail> Items);

public sealed record GetAdjustmentsQuery(Guid? WarehouseId, Guid? SupplierId, string? Status, string? Kind = null, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<AdjustmentSummary>>;

public sealed record GetAdjustmentQuery(Guid Id) : IQuery<AdjustmentDetail>;

public sealed record CreateAdjustmentCommand(Guid WarehouseId, DateOnly AdjustmentDate, string Reason, string? ReasonText) : ICommand<Guid>;

/// <summary><paramref name="CountedQuantity"/> is what the physical count found - the system's
/// own current quantity is captured automatically as <c>SystemQuantity</c>, never supplied by the
/// caller. <paramref name="BatchId"/> (INV-FIX-2/C5(b)) is required for a batch-tracked product
/// and rejected if given for an untracked one - an untracked line counts the whole product in the
/// warehouse, summed across every one of its own implicit batches.</summary>
public sealed record AddAdjustmentItemCommand(Guid AdjustmentId, Guid ProductId, Guid? BatchId, decimal CountedQuantity) : ICommand<Guid>;

public sealed record RemoveAdjustmentItemCommand(Guid Id) : ICommand;

public sealed record ConfirmAdjustmentCommand(Guid Id) : ICommand;

/// <summary>RV3 (INV-F6): discards a Draft adjustment (status Cancelled, no stock effect).</summary>
public sealed record CancelAdjustmentCommand(Guid Id) : ICommand;
