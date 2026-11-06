using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Receiving;

public sealed record StockReceiptItemDetail(
    Guid Id, Guid ProductId, decimal Quantity, string? BatchNumber, DateOnly? ExpiryDate, decimal? UnitValue, string? Notes,
    IReadOnlyList<string>? SerialNumbers = null);

public sealed record StockReceiptSummary(
    Guid Id, string ReceiptNumber, Guid SupplierId, Guid WarehouseId, Guid ContributionKindId, DateOnly ReceiptDate,
    string? ReferenceNumber, string Status, Guid ReceivedByEmployeeId, string? Notes, Guid? PurchaseOrderId = null);

public sealed record StockReceiptDetail(
    Guid Id, string ReceiptNumber, Guid SupplierId, Guid WarehouseId, Guid ContributionKindId, DateOnly ReceiptDate,
    string? ReferenceNumber, string Status, Guid ReceivedByEmployeeId, Guid? ConfirmedByEmployeeId,
    Guid? CancelledByEmployeeId, string? CancelReason, string? Notes, IReadOnlyList<StockReceiptItemDetail> Items, Guid? PurchaseOrderId = null,
    Guid? SeasonId = null);

public sealed record GetStockReceiptsQuery(Guid? WarehouseId, Guid? SupplierId, string? Status, string? Kind = null, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<StockReceiptSummary>>;

public sealed record GetStockReceiptQuery(Guid Id) : IQuery<StockReceiptDetail>;

public sealed record CreateStockReceiptCommand(
    Guid SupplierId, Guid WarehouseId, Guid ContributionKindId, DateOnly ReceiptDate, string? ReferenceNumber, string? Notes,
    Guid? PurchaseOrderId = null) : ICommand<Guid>;

public sealed record UpdateStockReceiptHeaderCommand(
    Guid Id, Guid SupplierId, Guid WarehouseId, Guid ContributionKindId, DateOnly ReceiptDate, string? ReferenceNumber, string? Notes) : ICommand;

public sealed record AddStockReceiptItemCommand(
    Guid ReceiptId, Guid ProductId, decimal Quantity, string? BatchNumber, DateOnly? ExpiryDate, decimal? UnitValue, string? Notes,
    IReadOnlyList<string>? SerialNumbers = null) : ICommand<Guid>;

public sealed record UpdateStockReceiptItemCommand(
    Guid Id, decimal Quantity, string? BatchNumber, DateOnly? ExpiryDate, decimal? UnitValue, string? Notes,
    IReadOnlyList<string>? SerialNumbers = null) : ICommand;

public sealed record RemoveStockReceiptItemCommand(Guid Id) : ICommand;

public sealed record ConfirmStockReceiptCommand(Guid Id) : ICommand;

public sealed record CancelStockReceiptCommand(Guid Id, string Reason) : ICommand;
