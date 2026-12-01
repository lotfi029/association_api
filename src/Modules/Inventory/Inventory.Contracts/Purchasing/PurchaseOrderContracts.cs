using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Purchasing;

/// <summary>KS-A2 (P7/P8): quantities only - no prices (D4).</summary>
/// <summary>SE-A3: <see cref="EstimatedUnitCost"/> appended (E4, read-only; null = «بلا سعر»).</summary>
public sealed record PurchaseOrderLineDetail(
    Guid Id, Guid ProductId, string? ProductNameAr, decimal Quantity, decimal ReceivedQuantity, string? Notes, decimal? EstimatedUnitCost = null,
    Guid? UomId = null, decimal? ConversionFactor = null);

/// <summary><see cref="KitchenId"/> is the store's kitchen (or the kitchen that raised the PO).</summary>
public sealed record PurchaseOrderSummary(
    Guid Id, string Number, Guid WarehouseId, string? WarehouseNameAr, Guid? KitchenId, Guid? SupplierId, string? SupplierNameAr,
    string Source, string Status, int LineCount, decimal OrderedQuantity, decimal ReceivedQuantity, DateTime CreatedAtUtc);

/// <summary>KV2-K11: <see cref="SourceProductionOrderId"/>, <see cref="SourcePlanId"/>, <see cref="SourceMealId"/> and
/// <see cref="Servings"/> are always null (the pre-V2 kitchen origin); a kitchen purchase carries <see cref="KitchenLineId"/>.</summary>
public sealed record PurchaseOrderDetail(
    Guid Id, string Number, Guid WarehouseId, string? WarehouseNameAr, Guid? KitchenId, Guid? SupplierId, string? SupplierNameAr,
    string Source, string Status, Guid? SourceKitchenId, Guid? SourceProductionOrderId, Guid? SourcePlanId, Guid? SourceMealId,
    int? Servings, string? Notes, string? CancelReason, DateTime CreatedAtUtc, DateTime? SentAtUtc, IReadOnlyList<PurchaseOrderLineDetail> Lines,
    Guid? SeasonId = null, Guid? KitchenLineId = null, string? KitchenLineNumber = null, DateOnly? RequestedDeliveryDate = null,
    Guid? KitchenRequestId = null, string? KitchenRequestNumber = null, Guid? KitchenApprovedByEmployeeId = null,
    DateTime? KitchenApprovedAtUtc = null, Guid? SentByEmployeeId = null);

/// <summary>KD-3: one line's estimated price at the kitchen approval (the real price is typed at receipt).</summary>
public sealed record KitchenApprovePurchaseOrderLine(Guid LineId, decimal? EstimatedUnitCost);

/// <summary>KD-3: the kitchen's approval of a kitchen-raised Draft purchase order (<c>Kitchen.Purchases.Approve</c>): the
/// vendor (required on the order before or with this call) and optional estimate changes. Draft → KitchenApproved.</summary>
public sealed record KitchenApprovePurchaseOrderCommand(
    Guid Id, Guid? SupplierId, IReadOnlyList<KitchenApprovePurchaseOrderLine>? Lines) : ICommand;

/// <summary>Filters: status, warehouse, <c>kind</c> (Main | Kitchen | All, default All here - a PO list
/// is not a stock list), kitchen, supplier, source.</summary>
public sealed record GetPurchaseOrdersQuery(
    string? Status, Guid? WarehouseId, string? Kind, Guid? KitchenId, Guid? SupplierId, string? Source, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<PurchaseOrderSummary>>;

public sealed record GetPurchaseOrderQuery(Guid Id) : IQuery<PurchaseOrderDetail>;

public sealed record CreatePurchaseOrderCommand(Guid WarehouseId, Guid? SupplierId, string? Notes) : ICommand<Guid>;

public sealed record UpdatePurchaseOrderHeaderCommand(Guid Id, Guid WarehouseId, Guid? SupplierId, string? Notes) : ICommand;

/// <summary>INV3 (ERD §6): <see cref="UomId"/> is the line's unit (default: the item's stock unit); its factor to the stock unit is
/// frozen on the line.</summary>
public sealed record AddPurchaseOrderLineCommand(Guid PurchaseOrderId, Guid ProductId, decimal Quantity, string? Notes, Guid? UomId = null) : ICommand<Guid>;

public sealed record UpdatePurchaseOrderLineCommand(Guid LineId, decimal Quantity, string? Notes) : ICommand;

public sealed record RemovePurchaseOrderLineCommand(Guid LineId) : ICommand;

/// <summary>Draft → Sent; a supplier is required (400 <c>PurchaseOrder.SupplierRequired</c>).</summary>
public sealed record SendPurchaseOrderCommand(Guid Id) : ICommand;

/// <summary>Draft/Sent with a reason; a PO with receipts → 409 <c>PurchaseOrder.HasReceipts</c>.</summary>
public sealed record CancelPurchaseOrderCommand(Guid Id, string Reason) : ICommand;

/// <summary>FIX-1 (A1): PartiallyReceived → ClosedShort (409 <c>PurchaseOrder.NotPartiallyReceived</c> otherwise); the
/// lines keep their received quantity and the kitchen tops up from what arrived.</summary>
public sealed record ClosePurchaseOrderShortCommand(Guid Id, string? Reason) : ICommand;
