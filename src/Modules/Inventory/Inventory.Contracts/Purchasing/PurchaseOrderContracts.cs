using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Purchasing;

/// <summary>KS-A2 (P7/P8): quantities only - no prices (D4).</summary>
/// <summary>SE-A3: <see cref="EstimatedUnitCost"/> appended (E4, read-only; null = «بلا سعر»).</summary>
public sealed record PurchaseOrderLineDetail(
    Guid Id, Guid ProductId, string? ProductNameAr, decimal Quantity, decimal ReceivedQuantity, string? Notes, decimal? EstimatedUnitCost = null,
    Guid? UomId = null, decimal? ConversionFactor = null);

/// <summary>D8: <see cref="FundId"/> pays for the order's receipts (the destination's fund when null);
/// <see cref="ToKitchen"/> = delivered to the kitchen store.</summary>
public sealed record PurchaseOrderSummary(
    Guid Id, string Number, Guid WarehouseId, string? WarehouseNameAr, Guid? FundId, Guid? SupplierId, string? SupplierNameAr,
    string Source, string Status, int LineCount, decimal OrderedQuantity, decimal ReceivedQuantity, DateTime CreatedAtUtc, bool ToKitchen = false,
    DateTime? SentForApprovalAtUtc = null, bool AwaitsFinance = false);

/// <summary>A production purchase carries <see cref="KitchenLineId"/> (the first line it serves); <see cref="FundId"/> pays (D8).</summary>
public sealed record PurchaseOrderDetail(
    Guid Id, string Number, Guid WarehouseId, string? WarehouseNameAr, Guid? FundId, Guid? SupplierId, string? SupplierNameAr,
    string Source, string Status, string? Notes, string? CancelReason, DateTime CreatedAtUtc, DateTime? SentAtUtc,
    IReadOnlyList<PurchaseOrderLineDetail> Lines, bool ToKitchen = false, Guid? KitchenLineId = null, string? KitchenLineNumber = null,
    DateOnly? RequestedDeliveryDate = null, Guid? SentByEmployeeId = null,
    DateTime? SentForApprovalAtUtc = null, Guid? SentForApprovalByEmployeeId = null, bool AwaitsFinance = false, bool KitchenRaised = false);

/// <summary>Filters: status, warehouse, <c>kind</c> (Main | Kitchen | All, default All here - a PO list
/// is not a stock list), supplier, source. PO-6S: <c>kitchen</c> true = orders the kitchen raised or delivered to a kitchen
/// warehouse («مخازن المطبخ»), false = the others.</summary>
public sealed record GetPurchaseOrdersQuery(
    string? Status, Guid? WarehouseId, string? Kind, Guid? SupplierId, string? Source, int? Page = null, int? PageSize = null,
    bool? AwaitsFinance = null, bool? Kitchen = null) : IQuery<IReadOnlyList<PurchaseOrderSummary>>;

public sealed record GetPurchaseOrderQuery(Guid Id) : IQuery<PurchaseOrderDetail>;

public sealed record CreatePurchaseOrderCommand(Guid WarehouseId, Guid? SupplierId, string? Notes) : ICommand<Guid>;

public sealed record UpdatePurchaseOrderHeaderCommand(Guid Id, Guid WarehouseId, Guid? SupplierId, string? Notes) : ICommand;

/// <summary>INV3 (ERD §6): <see cref="UomId"/> is the line's unit (default: the item's stock unit); its factor to the stock unit is
/// frozen on the line.</summary>
public sealed record AddPurchaseOrderLineCommand(Guid PurchaseOrderId, Guid ProductId, decimal Quantity, string? Notes, Guid? UomId = null) : ICommand<Guid>;

public sealed record UpdatePurchaseOrderLineCommand(Guid LineId, decimal Quantity, string? Notes) : ICommand;

public sealed record RemovePurchaseOrderLineCommand(Guid LineId) : ICommand;

/// <summary>PO-6S: Draft → InProgress («بدء التنفيذ») in one step (PurchaseOrders.Manage, or Kitchen.Purchases.Manage on a kitchen warehouse).</summary>
public sealed record SendPurchaseOrderCommand(Guid Id) : ICommand;

/// <summary>Draft/InProgress with a reason; a PO with receipts → 409 <c>PurchaseOrder.HasReceipts</c>.</summary>
public sealed record CancelPurchaseOrderCommand(Guid Id, string Reason) : ICommand;

/// <summary>FIX-1 (A1): PartiallyReceived → ClosedShort (409 <c>PurchaseOrder.NotPartiallyReceived</c> otherwise); the
/// lines keep their received quantity and the kitchen tops up from what arrived.</summary>
public sealed record ClosePurchaseOrderShortCommand(Guid Id, string? Reason) : ICommand;

/// <summary>PO-6S (G2/G3): the order's money - <see cref="Estimated"/> = Σ ordered × estimate, <see cref="RemainingEstimated"/>
/// = what is still to arrive × estimate (null figures = no estimate), <see cref="ReceivedValue"/> / <see cref="ReturnedValue"/>
/// from the submitted receipts and their returns, the Finance documents made from it, and the paying fund's balance.
/// <see cref="ExceedsBalance"/> = the remaining estimate is above the fund's balance net of its waiting expenses (a warning only).
/// Read with <c>Finance.Transactions.View</c>.</summary>
public sealed record PurchaseOrderMoney(
    Guid PurchaseOrderId, decimal? Estimated, decimal? RemainingEstimated, int UnpricedLines, decimal ReceivedValue, decimal ReturnedValue,
    Guid? FundId, string? FundNameAr, decimal? FundBalance, decimal? FundPendingExpenses, bool ExceedsBalance,
    IReadOnlyList<PurchaseOrderMoneyDocumentItem> Documents);

public sealed record PurchaseOrderMoneyDocumentItem(
    Guid Id, string Number, string Type, string Status, decimal Amount, bool NeedsReview, bool Reversed, Guid? SourceReceiptId, DateOnly Date);

public sealed record GetPurchaseOrderMoneyQuery(Guid Id) : IQuery<PurchaseOrderMoney>;
