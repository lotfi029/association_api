using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Production;

// KV2-K6 (BRD §9, §10, §10.4): production requests and lines, the supply plan, material requests, transfer receipt, the kitchen
// store view and the extras on lines. Quantities are in the item's V3 stock unit.

/// <summary>D3: a production line is the production document - meal, recipe version (null = the meal's current one), servings,
/// planned date, an optional sponsor, warehouse and name. The warehouse may stay empty while Draft.</summary>
public sealed record CreateProductionLineCommand(
    Guid MealId, int Servings, DateOnly PlannedDate, Guid? RecipeVersionId, Guid? SponsorSupplierId, Guid? WarehouseId,
    string? NameAr = null, string? Notes = null) : ICommand<Guid>;

/// <summary>D3: the warehouse changes until the line is In production (409 <c>Line.SourcesLocked</c> after).</summary>
public sealed record UpdateProductionLineCommand(
    Guid Id, int Servings, DateOnly PlannedDate, Guid? RecipeVersionId, Guid? WarehouseId = null, bool SetSources = false,
    string? Notes = null, bool SetNotes = false) : ICommand;

/// <summary><c>WarehouseId</c> is applied only when <c>SetSources</c> is true (older clients send neither).</summary>
public sealed record UpdateProductionLineRequest(
    int Servings, DateOnly PlannedDate, Guid? RecipeVersionId, Guid? WarehouseId = null, bool SetSources = false,
    string? Notes = null, bool SetNotes = false);

/// <summary>Owner (2026-12-02): a line's own name, in any status; null or blank shows the meal name.</summary>
public sealed record RenameProductionLineCommand(Guid Id, string? NameAr) : ICommand;

public sealed record RenameProductionLineRequest(string? NameAr);

public sealed record SetLineSponsorCommand(Guid Id, Guid? SponsorSupplierId) : ICommand;

public sealed record SetLineSponsorRequest(Guid? SponsorSupplierId);

public sealed record CancelProductionLineCommand(Guid Id, string? Reason) : ICommand;

public sealed record LineReasonRequest(string? Reason);

/// <summary>D5/D6: approve one Draft line - needs a warehouse (409 <c>Line.SourcesRequired</c>); the creator may
/// approve. Ingredients are copied from the recipe version (frozen), stock is given from the kitchen store first, then the line's
/// warehouse (first approved, first served); the rest is to buy. Returns the line's supply plan.</summary>
public sealed record ApproveProductionLineCommand(Guid Id) : ICommand<LineSupplyPlan>;

/// <summary>OP-120: <see cref="CreatedByEmployeeId"/> is the employee of the line's first status-history row; null when that row names
/// nobody.</summary>
public sealed record ProductionLineSummary(
    Guid Id, string Number, Guid MealId, string? MealNameAr,
    Guid? SponsorSupplierId, Guid RecipeVersionId, string? RecipeVersionCode, int PlannedServings, int ProducedServings, int OpenServings,
    DateOnly PlannedDate, string Status, string? ClosedReason, decimal? EstCost, decimal? EstPerServing, DateOnly? EstReadyDate, DateTime? ApprovedAtUtc,
    int RunCount, string? NameAr = null, string? StoredStatus = null, bool IsShort = false,
    Guid? WarehouseId = null, string? WarehouseNameAr = null, Guid? CreatedByEmployeeId = null, string? Notes = null)
{
    /// <summary>The line's own name, else its meal's name - what every screen shows before the number.</summary>
    public string? DisplayNameAr => NameAr ?? MealNameAr;
}

public sealed record LineIngredientItem(
    Guid ItemId, string? ItemNameAr, decimal PlannedPerServing, decimal PlannedTotal, bool IsExtra, Guid? ExtraId, bool ChargeToOverhead,
    decimal Received, decimal FromShared, decimal Returned, decimal Consumed, decimal Wasted, decimal Released, decimal ReceiptCancelled, decimal Retained,
    decimal Pending);

public sealed record LineMovementItem(
    Guid Id, Guid ItemId, string Kind, decimal Qty, decimal? Value, Guid? InvDocumentId, string? InvDocumentNumber, string? SourceType, Guid? SourceId, DateTime AtUtc);

public sealed record LineStatusItem(string? FromStatus, string ToStatus, string? Note, Guid? EmployeeId, DateTime AtUtc);

public sealed record ProductionLineDetail(
    ProductionLineSummary Line, IReadOnlyList<LineIngredientItem> Ingredients,
    IReadOnlyList<MaterialRequestSummary> MaterialRequests, IReadOnlyList<LineMovementItem> Movements, IReadOnlyList<LineStatusItem> History);

public sealed record GetProductionLineQuery(Guid Id) : IQuery<ProductionLineDetail>;

/// <summary>KW2: the lines list (kitchen scope, newest planned date first). With no <c>Page</c> it answers the newest 500
/// (X-Total-Count = every match); K-R0 adds the optional 0-based page pair (RV6). <c>Status</c> is one status or a comma list;
/// <c>Search</c> matches the line number or the meal name. <c>EstCost</c>/<c>EstPerServing</c> null without Kitchen.Costing.View.</summary>
public sealed record GetProductionLinesQuery(
    Guid? WarehouseId, Guid? MealId, string? Status, DateOnly? From, DateOnly? To,
    int? Page = null, int? PageSize = null, string? Search = null, bool? CreatedByMe = null) : IQuery<IReadOnlyList<ProductionLineSummary>>;

/// <summary>K-R0: the status chips' counts for the lines list - the list's own filters except its status (RD2 rule).</summary>
public sealed record GetProductionLineFacetsQuery(GetProductionLinesQuery Filter) : IQuery<ProductionLineFacets>;

public sealed record ProductionLineFacets(int Total, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Facets);

/// <summary>K-R0 (dashboard B): the production board of one kitchen for a day. Open lines planned on or before the date plus
/// the lines that finished that day, each in a lane, with material coverage (retained ÷ what the open servings need, the lowest
/// ingredient, 0..100; null when the line is not approved or needs nothing); and the meal batches that expire within 24 hours.</summary>
public sealed record GetKitchenBoardQuery(DateOnly? Date, string? Search = null) : IQuery<KitchenBoard>;

/// <summary><see cref="Status"/> is the line's display status (Draft, AwaitingMaterials, Ready, InProduction, Produced) - the list's
/// groups (KL-A4, Q1). <see cref="Lane"/> is the older four-lane name.</summary>
public sealed record KitchenBoardCard(ProductionLineSummary Line, string Lane, int? CoveragePercent, int MissingItems, string Status);

public sealed record KitchenBoardBatch(
    Guid Id, string Number, Guid MealId, string? MealNameAr, int Remaining, DateTime UseByUtc, decimal HoursLeft);

public sealed record KitchenBoard(
    DateOnly Date, IReadOnlyList<KitchenBoardCard> Cards, IReadOnlyList<KitchenBoardBatch> ExpiringBatches,
    int PlannedServings, int ProducedServings);


// ---------------------------------------------------------------- supply

public sealed record SupplyWarehouse(Guid WarehouseId, string WarehouseNameAr, decimal Available);

/// <summary>SU-1 for one item: required, consumed, retained, on its way; then from the store's shared stock and to buy (no zero
/// lines). KD-8: a kitchen takes stock only from its own store - <see cref="FromMain"/> is always 0 and <see cref="Warehouses"/>
/// always empty (kept for the contract's shape).</summary>
public sealed record SupplyPlanItem(
    Guid ItemId, string? ItemNameAr, decimal Required, decimal Consumed, decimal Retained, decimal Pending, decimal FromStore, decimal FromMain,
    decimal Purchase, decimal? Rate, IReadOnlyList<SupplyWarehouse> Warehouses);

public sealed record LineSupplyPlan(Guid LineId, string LineNumber, Guid? SourceWarehouseId, IReadOnlyList<SupplyPlanItem> Items);

public sealed record GetSupplyPlanQuery(Guid LineId, Guid? SourceWarehouseId) : IQuery<LineSupplyPlan>;

/// <summary>D8: «أمر شراء» on approved lines - what each line still has to buy. <c>DestinationWarehouseId</c> null = the kitchen
/// (the kitchen store);
/// <c>SupplierId</c> defaults to «الجمعية» (PO-supplier rule). <c>PurchaseOrderId</c> appends to an existing Draft PO of the same
/// destination. One purchase-only material request per line links it to the PO. 409 <c>Supply.NothingToBuy</c>.
/// KL-A3: <c>Items</c>, when sent, replace the computed buys (quantity in any of the item's units, an optional unit price in that unit,
/// the line it is for - default the first chosen line); <c>Notes</c> go on the PO; <c>SendForApproval</c> sends it to finance at once
/// (otherwise the draft stays with the kitchen). A PO's creation date is never taken from the caller.
/// <c>RequestKey</c>: the <c>Idempotency-Key</c> header, never the body - a repeat is done once.</summary>
public sealed record CreateLinePurchaseOrderCommand(
    IReadOnlyList<Guid> LineIds, Guid? DestinationWarehouseId, Guid? SupplierId, Guid? PurchaseOrderId, DateOnly? RequestedDeliveryDate,
    IReadOnlyList<LinePurchaseItem>? Items = null, string? Notes = null, bool SendForApproval = false, Guid? RequestKey = null)
    : ICommand<RequestPurchaseResult>;

public sealed record LinePurchaseItem(Guid ItemId, decimal Quantity, Guid? UomId = null, decimal? UnitPrice = null, Guid? LineId = null);

public sealed record CreateLinePurchaseOrderRequest(
    IReadOnlyList<Guid>? LineIds = null, Guid? DestinationWarehouseId = null, Guid? SupplierId = null, Guid? PurchaseOrderId = null,
    DateOnly? RequestedDeliveryDate = null, IReadOnlyList<LinePurchaseItem>? Items = null, string? Notes = null, bool SendForApproval = false);

public sealed record RequestPurchaseLine(Guid LineId, string LineNumber, Guid ItemId, decimal Quantity);

public sealed record RequestPurchaseResult(
    Guid PurchaseOrderId, bool Appended, DateOnly? RequestedDeliveryDate, IReadOnlyList<RequestPurchaseLine> Lines, Guid? DestinationWarehouseId = null);

public sealed record MaterialRequestLineItem(
    Guid ItemId, string? ItemNameAr, decimal TransferQty, decimal ReceivedQty, decimal PurchaseQty, decimal PurchaseReceivedQty,
    decimal PurchaseNotOrderedQty = 0, string? PurchaseNotOrderedReason = null);

public sealed record MaterialRequestSummary(
    Guid Id, string Number, Guid? LineId, string? LineNumber, Guid SourceWarehouseId, DateOnly NeededBy, string Status,
    Guid? TransferDocumentId, string? TransferDocumentNumber, string? TransferStatus, Guid? PurchaseOrderId, string? PurchaseOrderNumber,
    string? PurchaseOrderStatus, DateOnly? RequestedDeliveryDate, string? RejectReason, DateTime? SubmittedAtUtc, IReadOnlyList<MaterialRequestLineItem> Lines);

public sealed record GetMaterialRequestsQuery(Guid? LineId, string? Status) : IQuery<IReadOnlyList<MaterialRequestSummary>>;

public sealed record GetMaterialRequestQuery(Guid Id) : IQuery<MaterialRequestSummary>;

/// <summary>SU-3: cancel a request whose transfer has not been dispatched (its ST Draft is soft-deleted).</summary>
public sealed record CancelMaterialRequestCommand(Guid Id, string? Reason) : ICommand;

/// <summary>SU-2: the kitchen receives an InTransit transfer into its store; the received quantities (default: as sent) are
/// attributed to the request's line (SU-6); a shortfall needs a reason (V3 two-step receive).</summary>
public sealed record ReceiveKitchenTransferCommand(Guid DocumentId, IReadOnlyList<ReceiveTransferLine>? Lines, string? ShortfallReason)
    : ICommand<ReceiveTransferResult>;

public sealed record ReceiveTransferLine(Guid DocumentLineId, decimal ReceivedQty);

/// <summary>KD-4: the kitchen receives a sent purchase order into its store - the quantity (in the PO line's unit) and the real
/// price per that unit per PO line; the file (PDF / JPG / PNG ≤ 10 MB) is the supplier's invoice or delivery note.
/// <c>RequestKey</c>: the <c>Idempotency-Key</c> header, never the body - a repeat is done once.</summary>
public sealed record ReceiveKitchenPurchaseCommand(
    Guid PurchaseOrderId, IReadOnlyList<ReceivePurchaseLine> Lines, string? Notes, byte[]? FileContent, string? FileName, bool FileTooLarge,
    Guid? RequestKey = null)
    : ICommand<ReceiveTransferResult>;

/// <summary>KPW: <see cref="UpdatePrice"/> = «تحديث سعر الصنف؟» - the received price becomes the item's price for the PO's supplier.</summary>
public sealed record ReceivePurchaseLine(Guid PurchaseOrderLineId, decimal Qty, decimal Rate, bool UpdatePrice = false);

public sealed record ReceivePurchaseRequest(IReadOnlyList<ReceivePurchaseLine> Lines, string? Notes);

public sealed record ReceiveTransferRequest(IReadOnlyList<ReceiveTransferLine>? Lines, string? ShortfallReason);

public sealed record ReceiveTransferResult(Guid DocumentId, string Number, IReadOnlyList<ReceivedTransferItem> Lines);

/// <summary>V5: <see cref="TransitLossValue"/> = shortfall × the dispatch rate.</summary>
public sealed record ReceivedTransferItem(
    Guid DocumentLineId, Guid ItemId, decimal SentQty, decimal ReceivedQty, decimal? Rate, decimal TransitLossQty, decimal? TransitLossValue);

/// <summary>The kitchen's transfers (Draft = waiting for Inventory to dispatch, InTransit = to receive, Submitted = received).</summary>
public sealed record GetKitchenTransfersQuery(Guid? LineId, Guid? DocumentId = null) : IQuery<IReadOnlyList<KitchenTransferItem>>;

public sealed record KitchenTransferItem(
    Guid DocumentId, string Number, string Status, Guid? SourceWarehouseId, Guid MaterialRequestId, string MaterialRequestNumber, Guid? LineId,
    string? LineNumber, DateTime? DispatchedAtUtc, DateTime? ReceivedAtUtc, string? ShortfallReason, IReadOnlyList<ReceivedTransferItem> Lines);

/// <summary>KL-A6 «مواد المطبخ»: per item of one kitchen warehouse (default: the list's default) - its balance, what lines hold
/// (attributed), the free stock (shared), and what is on its way to it (<see cref="KitchenStoreItem.InTransit"/>: transfers sent and
/// not received, plus what started purchase orders have not received yet, in the stock unit). An item that is only on its way is
/// listed with a zero balance.</summary>
public sealed record GetKitchenStoreQuery(Guid? WarehouseId = null) : IQuery<KitchenStoreView>;

/// <summary>K-R3 (store A): one item's line movements in a kitchen store, newest first (at most 200).</summary>
public sealed record GetKitchenStoreItemQuery(Guid ItemId, Guid? WarehouseId = null) : IQuery<KitchenStoreItemMovements>;

public sealed record KitchenStoreItemMovements(Guid ItemId, string? ItemNameAr, IReadOnlyList<KitchenStoreItemMovement> Movements);

/// <summary><c>Kind</c> is the movement's name (Received, FromShared, Returned, Consumed, Wasted, Released, ReceiptCancelled);
/// <c>Value</c> is null without <c>Kitchen.Costing.View</c>.</summary>
public sealed record KitchenStoreItemMovement(DateTime AtUtc, Guid LineId, string? LineNumber, string Kind, decimal Qty, decimal? Value, string? DocumentNumber);

public sealed record KitchenStoreView(Guid? StoreWarehouseId, string? StoreNameAr, IReadOnlyList<KitchenStoreItem> Items);

public sealed record KitchenStoreItem(Guid ItemId, string? ItemNameAr, decimal Qty, decimal? Rate, decimal? Value, decimal Attributed, decimal Shared, decimal InTransit);

// ---------------------------------------------------------------- extras (BRD §10.4, FR-017 on lines)

/// <summary>EX-1/EX-2: preview the value and its effect on the line's cost per serving.</summary>
public sealed record PreviewProductionExtraQuery(Guid LineId, Guid ItemId, decimal Quantity) : IQuery<ProductionExtraPreview>;

public sealed record ProductionExtraPreview(
    Guid LineId, Guid ItemId, decimal Quantity, decimal? UnitValue, decimal? Value, decimal? EstCost, decimal? EstPerServing, decimal? NewPerServing);

/// <summary>Plan A1: an extra goes on the line at once (no approval). Kind / reason / charge are optional: the kind defaults to
/// RecipeIncrease when the item is already in the recipe, else OutsideRecipe; the reason to Other; the charge to Production.
/// <c>RequestKey</c>: the <c>Idempotency-Key</c> header, never the body - a repeat is done once.</summary>
public sealed record CreateProductionExtraCommand(
    Guid LineId, Guid ItemId, decimal Quantity, string? Kind, string? ReasonCategory, string? ReasonText, string? Charge,
    [property: JsonIgnore] Guid? RequestKey = null)
    : ICommand<ProductionExtraCreated>;

public sealed record ProductionExtraCreated(Guid Id, string Number, string Status);

/// <summary>Plan A1 (Q3): change an extra's quantity and details while its line has not produced it.</summary>
public sealed record EditProductionExtraCommand(
    Guid Id, decimal Quantity, string? Kind, string? ReasonCategory, string? ReasonText, string? Charge) : ICommand;

public sealed record EditProductionExtraRequest(decimal Quantity, string? Kind, string? ReasonCategory, string? ReasonText, string? Charge);

/// <summary>Plan A1: «حذف من البند» (the route name stays <c>cancel</c>); the reason is optional.</summary>
public sealed record CancelProductionExtraCommand(Guid Id, string? Reason) : ICommand;

public sealed record GetProductionExtrasQuery(Guid? LineId, string? Status) : IQuery<IReadOnlyList<ProductionExtraSummary>>;

/// <summary>EX-6: <see cref="SuggestRecipeUpdate"/> = the same meal and item had 3+ extras in the last 30 days.
/// <see cref="Editable"/> = still on the line and the line has not produced it (edit and remove allowed).</summary>
public sealed record ProductionExtraSummary(
    Guid Id, string Number, Guid LineId, string? LineNumber, Guid MealId, string? MealNameAr, Guid ItemId, string? ItemNameAr,
    string Kind, decimal Quantity, string ReasonCategory, string? ReasonText, string Charge, decimal? EstimatedValue, string Status,
    Guid RequestedByEmployeeId, DateTime RequestedAtUtc, bool SuggestRecipeUpdate, bool Cancellable, bool Editable);

public sealed record GetProductionExtraQuery(Guid Id) : IQuery<ProductionExtraSummary>;

// ---------------------------------------------------------------- D4: production settings

/// <summary>D4 «إعدادات الإنتاج»: the default production warehouse (optional), and the numbers that the kitchen's pages and its
/// notifications follow (association_docs#300, #301): <c>MealsExpiringHours</c> = a meal batch is near its end from this many hours before
/// (1 to 168); <c>DraftOrderDays</c> = a draft order waits too long after this many days; <c>LineShortDays</c> = a line short of materials
/// waits for someone from this many days before its planned day; <c>LineFinishDays</c> = a line in production waits to be finished after this
/// many days (each 1 to 365).</summary>
public sealed record ProductionSettings(
    Guid? DefaultWarehouseId, string? DefaultWarehouseNameAr, int MealsExpiringHours, int DraftOrderDays, int LineShortDays, int LineFinishDays);

public sealed record GetProductionSettingsQuery : IQuery<ProductionSettings>;

/// <summary>What is null stays as it is.</summary>
public sealed record UpdateProductionSettingsCommand(
    Guid? DefaultWarehouseId, int? MealsExpiringHours = null, int? DraftOrderDays = null, int? LineShortDays = null, int? LineFinishDays = null)
    : ICommand<ProductionSettings>;

public sealed record UpdateProductionSettingsRequest(
    Guid? DefaultWarehouseId, int? MealsExpiringHours = null, int? DraftOrderDays = null, int? LineShortDays = null, int? LineFinishDays = null);

// ---------------------------------------------------------------- KL-A6: «مخازن المطبخ»

/// <summary>KL-A6: one warehouse on the kitchen's list. <c>OpenLines</c> = open production lines that use it (it can't be
/// removed while any).</summary>
public sealed record KitchenWarehouseItem(
    Guid Id, Guid WarehouseId, string? WarehouseCode, string? WarehouseNameAr, bool WarehouseIsActive, bool IsDefault, int SortOrder, int OpenLines);

public sealed record GetKitchenWarehousesQuery : IQuery<IReadOnlyList<KitchenWarehouseItem>>;

/// <summary>Adds a warehouse (active). The first one becomes the default; <c>MakeDefault</c> makes it the default.</summary>
public sealed record AddKitchenWarehouseCommand(Guid WarehouseId, bool MakeDefault) : ICommand<Guid>;

public sealed record AddKitchenWarehouseRequest(Guid WarehouseId, bool MakeDefault = false);

public sealed record RemoveKitchenWarehouseCommand(Guid Id) : ICommand;

public sealed record SetDefaultKitchenWarehouseCommand(Guid Id) : ICommand;

// ---------------------------------------------------------------- materials of one line

/// <summary>D5/D6: one item of a line. Before approval only <c>Needed</c> is meaningful; after it, <c>FromStore</c> (the kitchen
/// store's extra given to the line), <c>FromWarehouse</c> (taken from the line's warehouse), <c>OnOrder</c> and <c>ToBuy</c>.</summary>
public sealed record LineMaterialItem(
    Guid ItemId, string? ItemNameAr, decimal Needed, decimal FromStore, decimal FromWarehouse, decimal Consumed, decimal OnOrder, decimal ToBuy,
    decimal? UnitPrice, decimal? Value);

public sealed record LineMaterialsView(Guid LineId, string Number, bool Approved, IReadOnlyList<LineMaterialItem> Items, decimal? TotalValue);

public sealed record GetLineMaterialsQuery(Guid LineId) : IQuery<LineMaterialsView>;

// ---------------------------------------------------------------- other costs (KOC, on lines only)

/// <summary>KOC: a «تكلفة أخرى» of a production line, paid from the fund that serves the kitchen. <c>PaymentStatus</c>: Recording (the Finance
/// draft is still being created), Draft, PendingApproval, Approved, Rejected, Cancelled, Reversed. Money null without
/// <c>Kitchen.Costing.View</c>.</summary>
public sealed record LineOtherCost(
    Guid Id, Guid LineId, string? LineNumber, string? LineNameAr, string NameAr, decimal? UnitAmount, decimal Quantity, decimal? Total, string? Note,
    Guid ExpenseId, string? ExpenseNumber, string PaymentStatus, bool PaymentNeedsReview, Guid? ByEmployeeId, DateTime AtUtc);

public sealed record GetLineOtherCostsQuery(Guid LineId) : IQuery<IReadOnlyList<LineOtherCost>>;

/// <summary><c>RequestKey</c>: the <c>Idempotency-Key</c> header - a repeat adds the cost once.</summary>
public sealed record AddLineOtherCostCommand(Guid LineId, string NameAr, decimal UnitAmount, decimal Quantity, string? Note, Guid? RequestKey = null)
    : ICommand<Guid>;

public sealed record UpdateLineOtherCostCommand(Guid LineId, Guid CostId, string NameAr, decimal UnitAmount, decimal Quantity, string? Note) : ICommand;

public sealed record RemoveLineOtherCostCommand(Guid LineId, Guid CostId, string? Reason) : ICommand;

/// <summary>The body of a line's other cost (the line is the route's).</summary>
public sealed record LineOtherCostRequest(string NameAr, decimal UnitAmount, decimal Quantity, string? Note);

/// <summary>KOC: names used before (the add window's suggestions), most used first.</summary>
public sealed record GetOtherCostNamesQuery(string? Search) : IQuery<IReadOnlyList<string>>;

/// <summary>Line names by id (≤ 150): its own name, else its meal's - so a screen shows names, never codes.</summary>
public sealed record GetProductionLineNamesQuery(IReadOnlyList<Guid> Ids) : IQuery<IReadOnlyList<ProductionLineName>>;

public sealed record ProductionLineName(Guid Id, string Number, string? NameAr);

/// <summary>KL-A2: what a new line would need before it is added - per ingredient, in stock units, money null without Costing.View.</summary>
public sealed record GetProductionLinePreviewQuery(Guid MealId, Guid? RecipeVersionId, int Servings, Guid? WarehouseId) : IQuery<ProductionLinePreview>;

public sealed record ProductionLinePreviewItem(
    Guid ItemId, string? ItemNameAr, string? UnitNameAr, decimal Needed, decimal InStore, decimal InWarehouse, bool Enough,
    decimal? UnitPrice, string PriceSource, decimal? Value);

public sealed record ProductionLinePreview(
    Guid RecipeVersionId, int Servings, IReadOnlyList<ProductionLinePreviewItem> Items, bool AllEnough, decimal? EstimatedTotal, decimal? EstimatedPerServing);

/// <summary>KLF (H3): what closed lines still keep, returned by hand through <c>POST /production-lines/{id}/return-leftover</c>.</summary>
public sealed record GetLineLeftoversQuery : IQuery<IReadOnlyList<LineLeftover>>;

public sealed record LineLeftover(
    Guid LineId, string Number, string? NameAr, Guid? WarehouseId, string? WarehouseNameAr, DateOnly PlannedDate, DateTime? ClosedAtUtc,
    IReadOnlyList<LineLeftoverItem> Items);

public sealed record LineLeftoverItem(Guid ItemId, string ItemNameAr, string? StockUomNameAr, decimal Qty);

/// <summary>KLF (H2): the hidden kitchen store's retirement - <c>None</c> (there is no store), <c>Pending</c> (still active, not
/// tried yet in this process), <c>Failed</c> (the last try failed - <see cref="Code"/> and its Arabic <see cref="Message"/>),
/// <c>Done</c> (the store is retired).</summary>
public sealed record StoreRetirementStatus(string Status, string? Code, string? Message, DateTime? AtUtc);
