using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Transfers;

public sealed record TransferItemDetail(Guid Id, Guid ProductId, Guid BatchId, decimal DispatchedQuantity, decimal? ReceivedQuantity);

public sealed record TransferSummary(
    Guid Id, string TransferNumber, Guid SourceWarehouseId, Guid DestinationWarehouseId, string Status,
    DateOnly? DispatchDate, DateOnly? ReceiptDate, string? Notes);

public sealed record TransferDetail(
    Guid Id, string TransferNumber, Guid SourceWarehouseId, Guid DestinationWarehouseId, string Status,
    DateOnly? DispatchDate, Guid? DispatchedByEmployeeId, DateOnly? ReceiptDate, Guid? ReceivedByEmployeeId,
    string? DiscrepancyReason, string? Notes, IReadOnlyList<TransferItemDetail> Items);

public sealed record GetTransfersQuery(Guid? WarehouseId, Guid? SupplierId, string? Status, string? Kind = null, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<TransferSummary>>;

public sealed record GetTransferQuery(Guid Id) : IQuery<TransferDetail>;

public sealed record CreateTransferCommand(Guid SourceWarehouseId, Guid DestinationWarehouseId, string? Notes) : ICommand<Guid>;

/// <summary>FEFO-allocated against the source warehouse's current stock at add-time, the same
/// shape as N7's Distribution lines - no explicit batch override exists for a transfer.</summary>
public sealed record AddTransferItemCommand(Guid TransferId, Guid ProductId, decimal Quantity) : ICommand<IReadOnlyList<Guid>>;

public sealed record RemoveTransferItemCommand(Guid Id) : ICommand;

public sealed record DispatchTransferCommand(Guid Id) : ICommand;

/// <summary>FR-TRF-004: one received quantity per line. A line left out of
/// <paramref name="Items"/> is treated as fully received (its dispatched quantity, unchanged).</summary>
public sealed record ReceiveTransferItem(Guid TransferItemId, decimal ReceivedQuantity);

public sealed record ReceiveTransferCommand(Guid Id, IReadOnlyList<ReceiveTransferItem> Items, string? DiscrepancyReason) : ICommand;

public sealed record CancelTransferCommand(Guid Id) : ICommand;
