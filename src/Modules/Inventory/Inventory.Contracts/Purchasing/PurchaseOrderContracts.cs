using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Purchasing;

/// <summary>KS-A2 (P7/P8): quantities only - no prices (D4).</summary>
/// <summary>SE-A3: <see cref="EstimatedUnitCost"/> appended (E4, read-only; null = «بلا سعر»).</summary>
public sealed record PurchaseOrderLineDetail(
    Guid Id, Guid ProductId, string? ProductNameAr, decimal Quantity, decimal ReceivedQuantity, string? Notes, decimal? EstimatedUnitCost = null,
    Guid? UomId = null, decimal? ConversionFactor = null);

/// <summary><see cref="ToKitchen"/> = delivered to a kitchen warehouse («مخازن المطبخ») or the retired kitchen store.
/// OP-120: <see cref="CreatedByEmployeeId"/> is null on an order the system raised from the kitchen.
/// <see cref="RequestedDeliveryDate"/> = the date the goods are needed by; null = none was given. <see cref="IsLate"/> = that date has
/// passed and the goods of a confirmed order are still to come (association_docs#297).</summary>
public sealed record PurchaseOrderSummary(
    Guid Id, string Number, Guid WarehouseId, string? WarehouseNameAr, Guid? SupplierId, string? SupplierNameAr,
    string Source, string Status, int LineCount, decimal OrderedQuantity, decimal ReceivedQuantity, DateTime CreatedAtUtc, bool ToKitchen = false,
    Guid? CreatedByEmployeeId = null, DateOnly? RequestedDeliveryDate = null, bool IsLate = false);

/// <summary>A production purchase carries <see cref="KitchenLineId"/> (null when it serves several lines); <see cref="FundId"/> is the fund
/// that serves the kitchen or the store today: the one its receipts are paid from. <see cref="IsLate"/>: as in the list.</summary>
public sealed record PurchaseOrderDetail(
    Guid Id, string Number, Guid WarehouseId, string? WarehouseNameAr, Guid? FundId, Guid? SupplierId, string? SupplierNameAr,
    string Source, string Status, string? Notes, string? CancelReason, DateTime CreatedAtUtc, DateTime? SentAtUtc,
    IReadOnlyList<PurchaseOrderLineDetail> Lines, bool ToKitchen = false, Guid? KitchenLineId = null, string? KitchenLineNumber = null,
    DateOnly? RequestedDeliveryDate = null, Guid? SentByEmployeeId = null, bool KitchenRaised = false,
    IReadOnlyList<Needs.DocumentNeedChip>? Needs = null, bool IsLate = false);

/// <summary>Filters: status, warehouse, <c>kind</c> (Main | Kitchen | All, default All here - a PO list
/// is not a stock list), supplier, source. PO-6S: <c>kitchen</c> true = orders the kitchen raised or delivered to a kitchen
/// warehouse («مخازن المطبخ»), false = the others. association_docs#241: <c>search</c> = part of the order's number or of its
/// supplier's name; <c>awaitingReceipt</c> true = confirmed and not wholly received (InProgress, PartiallyReceived), false = the
/// others; <c>from</c> / <c>to</c> = the Cairo days the order was written on, both included. association_docs#235: <c>itemId</c> = the orders
/// with a line of that item or of one of its variants.</summary>
public sealed record GetPurchaseOrdersQuery(
    string? Status, Guid? WarehouseId, string? Kind, Guid? SupplierId, string? Source, int? Page = null, int? PageSize = null,
    bool? Kitchen = null, bool? CreatedByMe = null, string? Search = null, bool? AwaitingReceipt = null,
    DateOnly? From = null, DateOnly? To = null, Guid? ItemId = null) : IQuery<IReadOnlyList<PurchaseOrderSummary>>;

/// <summary>association_docs#246: how many of the caller's orders wait for receipt from each of these suppliers (100 at most: the ids travel in the address, which has a length limit):
/// as many as <see cref="GetPurchaseOrdersQuery"/> lists with <c>awaitingReceipt</c>. One with none has no row.</summary>
public sealed record GetOrdersAwaitingBySupplierQuery(IReadOnlyList<Guid>? SupplierIds) : IQuery<IReadOnlyList<SupplierOrdersAwaiting>>;

public sealed record SupplierOrdersAwaiting(Guid SupplierId, int Count);

public sealed record GetPurchaseOrderQuery(Guid Id) : IQuery<PurchaseOrderDetail>;

public sealed record CreatePurchaseOrderCommand(
    Guid WarehouseId, Guid? SupplierId, string? Notes, DateOnly? RequestedDeliveryDate = null) : ICommand<Guid>;

/// <summary><see cref="RequestedDeliveryDate"/> is written only when <see cref="SetsRequestedDeliveryDate"/>: an edit that sends
/// no date leaves the order's own (the kitchen's, on an order it raised); one that sends null clears it.</summary>
public sealed record UpdatePurchaseOrderHeaderCommand(
    Guid Id, Guid WarehouseId, Guid? SupplierId, string? Notes, DateOnly? RequestedDeliveryDate = null,
    bool SetsRequestedDeliveryDate = false) : ICommand;

/// <summary>INV3 (ERD §6): <see cref="UomId"/> is the line's unit (default: the item's stock unit); its factor to the stock unit is
/// frozen on the line.</summary>
public sealed record AddPurchaseOrderLineCommand(Guid PurchaseOrderId, Guid ProductId, decimal Quantity, string? Notes, Guid? UomId = null) : ICommand<Guid>;

public sealed record UpdatePurchaseOrderLineCommand(Guid LineId, decimal Quantity, string? Notes) : ICommand;

public sealed record RemovePurchaseOrderLineCommand(Guid LineId) : ICommand;

/// <summary>PO-6S: Draft → InProgress («تأكيد الأمر») in one step (PurchaseOrders.Manage, or Kitchen.Purchases.Manage on a kitchen warehouse).</summary>
public sealed record SendPurchaseOrderCommand(Guid Id) : ICommand;

/// <summary>Draft/InProgress with a reason; a PO with receipts → 409 <c>PurchaseOrder.HasReceipts</c>.</summary>
public sealed record CancelPurchaseOrderCommand(Guid Id, string Reason) : ICommand;

/// <summary>FIX-1 (A1): PartiallyReceived → ClosedShort (409 <c>PurchaseOrder.NotPartiallyReceived</c> otherwise); the
/// lines keep their received quantity and the kitchen tops up from what arrived.</summary>
public sealed record ClosePurchaseOrderShortCommand(Guid Id, string? Reason) : ICommand;

/// <summary>PO-6S (G2/G3): the order's money - <see cref="Estimated"/> = Σ ordered × estimate, <see cref="RemainingEstimated"/>
/// = what is still to arrive × estimate (null figures = no estimate), <see cref="ReceivedValue"/> / <see cref="ReturnedValue"/>
/// from the submitted receipts and their returns, the Finance documents made from it, and the paying fund's balance.
/// <see cref="FundPendingExpenses"/> = the money that already waits to leave the fund (Finance's <c>FundCheck.Waiting</c>).
/// <see cref="ExceedsBalance"/> = the remaining estimate is above the fund's balance net of that (a warning only).
/// Read with <c>Finance.Transactions.View</c>; the fund's two figures are null for a caller whose funds don't include it.</summary>
public sealed record PurchaseOrderMoney(
    Guid PurchaseOrderId, decimal? Estimated, decimal? RemainingEstimated, int UnpricedLines, decimal ReceivedValue, decimal ReturnedValue,
    Guid? FundId, string? FundNameAr, decimal? FundBalance, decimal? FundPendingExpenses, bool ExceedsBalance,
    IReadOnlyList<PurchaseOrderMoneyDocumentItem> Documents);

public sealed record PurchaseOrderMoneyDocumentItem(
    Guid Id, string Number, string Type, string Status, decimal Amount, bool NeedsReview, bool Reversed, Guid? SourceReceiptId, DateOnly Date);

public sealed record GetPurchaseOrderMoneyQuery(Guid Id) : IQuery<PurchaseOrderMoney>;

/// <summary>association_docs#138: does the order's fund cover what remains to receive? A warning only. <see cref="Amount"/> is the
/// order's own remaining estimate, null for a caller who may not see the order's money. <see cref="Balance"/>, <see cref="Waiting"/>
/// and <see cref="Missing"/> are Finance's: null (never 0) for a caller who may not see the fund's money, who gets only
/// <see cref="Enough"/>.</summary>
public sealed record PurchaseOrderFundCheck(
    Guid FundId, string FundNameAr, bool IsActive, decimal? Amount, decimal? Balance, decimal? Waiting, decimal? Missing, bool Enough);

/// <summary><c>GET /api/inventory/purchase-orders/{id}/fund-check</c>: null (204) without a fund, a price or anything left to receive.</summary>
public sealed record GetPurchaseOrderFundCheckQuery(Guid Id) : IQuery<PurchaseOrderFundCheck?>;
