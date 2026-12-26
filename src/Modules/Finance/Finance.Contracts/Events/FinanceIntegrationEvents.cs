using BuildingBlocks.Events;

namespace Finance.Contracts.Events;

/// <summary>
/// F6 (D-FIN-3/D-FIN-20, widened by O5). Raised by Inventory's stock entry submit (INV2; was <c>ConfirmStockReceiptHandler</c>), in the same save as the
/// stock write, when a Goods receipt from a <b>Vendor</b> is confirmed - into a kitchen store or against a kitchen-raised
/// purchase order (a draft under «مشتريات المطبخ») or into any other warehouse (a draft under «مشتريات المخزن»). The category
/// follows the warehouse and the order, never the fund. A donor's receipt raises nothing (in-kind value
/// is not money spent). Consumed by Finance's <c>VendorReceiptConfirmedHandler</c>, which records a Draft expense.
/// <para>
/// Declared by the consumer (the Kitchen-events convention). IDs and primitives only. <see cref="ValuedTotal"/> is
/// Σ quantity × unit value over the valued lines, 2 decimals; the draft is at 0 («بلا سعر») when no line is valued.
/// </para>
/// <para>
/// <b>Once shipped, never rename this type, move its namespace or assembly, or remove a property</b> - the outbox stores the
/// assembly-qualified name and resolves it outside any per-message try/catch (K0). Only adding a nullable property is safe.
/// </para>
/// </summary>
/// <remarks>KPW: <see cref="FundId"/> (appended, nullable) is the receiving warehouse's fund; when set, the draft is on that
/// fund. Null (an older event, or a warehouse with no fund yet) means the General fund. <see cref="KitchenId"/> is always null
/// since PNK; an older event that has it is a purchase of the kitchen.</remarks>
public sealed record VendorReceiptConfirmed(
    Guid EventId, DateTimeOffset OccurredAtUtc,
    Guid ReceiptId, string ReceiptNumber, DateOnly ReceiptDate, Guid SupplierId, Guid WarehouseId, Guid? KitchenId,
    Guid? PurchaseOrderId, Guid? SeasonId, decimal ValuedTotal, int ValuedLineCount, int UnvaluedLineCount,
    Guid? FundId = null) : IIntegrationEvent;

/// <summary>F6. Raised by Inventory's stock entry cancel of a submitted receipt (INV2; was <c>CancelStockReceiptHandler</c> - the only path that changes a
/// confirmed receipt's status, F0 N5), vendor receipts only. Finance cancels the draft (Draft/Pending, with the history
/// reason «أُلغي إيصال الاستلام») or flags an approved one <c>NeedsReview</c>. Same shipping rule as above.</summary>
public sealed record VendorReceiptCancelled(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReceiptId, string ReceiptNumber, string? Reason) : IIntegrationEvent;

/// <summary>PO-6S (G1). Raised by Inventory when a return of a vendor's purchase receipt is submitted. Finance records a
/// Draft income «مرتجع مشتريات» on the same fund rule as the receipt (the PO's fund, else the warehouse's). Same shipping
/// rule as <see cref="VendorReceiptConfirmed"/> (K0): never rename, move or remove a property.</summary>
public sealed record VendorReturnConfirmed(
    Guid EventId, DateTimeOffset OccurredAtUtc,
    Guid ReturnId, string ReturnNumber, DateOnly ReturnDate, Guid SupplierId, Guid WarehouseId, Guid? PurchaseOrderId,
    Guid? OriginalReceiptId, decimal ValuedTotal, int ValuedLineCount, int UnvaluedLineCount, Guid? FundId) : IIntegrationEvent;

/// <summary>PO-6S (G1). A submitted purchase return was cancelled: Finance cancels its Draft/Pending income, or flags an
/// approved one <c>NeedsReview</c> (the receipt-cancel rule). Same shipping rule.</summary>
public sealed record VendorReturnCancelled(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid ReturnId, string ReturnNumber, string? Reason) : IIntegrationEvent;
