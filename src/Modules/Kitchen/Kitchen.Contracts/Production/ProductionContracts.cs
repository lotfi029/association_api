using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Production;

// KV2-K6 (BRD §9, §10, §10.4): production requests and lines, the supply plan, material requests, transfer receipt, the kitchen
// store view and the extras on lines. Quantities are in the item's V3 stock unit.

public sealed record NewProductionLine(
    Guid MealId, int Servings, DateOnly PlannedDate, Guid? SponsorSupplierId, Guid? RecipeVersionId, string? NameAr = null);

/// <summary>PQ-1: kitchen required, season defaults to the kitchen's Active one; PQ-8 (quick request) = one line.</summary>
public sealed record CreateProductionRequestCommand(
    Guid KitchenId, Guid? SeasonId, Guid? SponsorSupplierId, DateOnly? RequestedOn, DateOnly? PeriodFrom, DateOnly? PeriodTo,
    Guid? ResponsibleEmployeeId, string? Notes, IReadOnlyList<NewProductionLine>? Lines, string? NameAr = null, Guid? SupplierId = null) : ICommand<Guid>;

public sealed record UpdateProductionRequestCommand(
    Guid Id, Guid? SponsorSupplierId, DateOnly RequestedOn, DateOnly? PeriodFrom, DateOnly? PeriodTo, Guid? ResponsibleEmployeeId, string? Notes,
    string? NameAr = null, Guid? SupplierId = null) : ICommand;

public sealed record UpdateProductionRequestRequest(
    Guid? SponsorSupplierId, DateOnly RequestedOn, DateOnly? PeriodFrom, DateOnly? PeriodTo, Guid? ResponsibleEmployeeId, string? Notes, string? NameAr = null,
    Guid? SupplierId = null);

public sealed record AddProductionLineCommand(Guid RequestId, NewProductionLine Line) : ICommand<Guid>;

public sealed record UpdateProductionLineCommand(Guid Id, int Servings, DateOnly PlannedDate, Guid? RecipeVersionId) : ICommand;

public sealed record UpdateProductionLineRequest(int Servings, DateOnly PlannedDate, Guid? RecipeVersionId);

/// <summary>Owner (2026-12-02): a line's own name, in any status; null or blank shows the meal name.</summary>
public sealed record RenameProductionLineCommand(Guid Id, string? NameAr) : ICommand;

public sealed record RenameProductionLineRequest(string? NameAr);

public sealed record SetLineSponsorCommand(Guid Id, Guid? SponsorSupplierId) : ICommand;

public sealed record SetLineSponsorRequest(Guid? SponsorSupplierId);

public sealed record CancelProductionLineCommand(Guid Id, string? Reason) : ICommand;

public sealed record LineReasonRequest(string? Reason);

/// <summary>PQ-7: approve every Draft line - ingredients copied from the recipe version (frozen), estimates frozen at the store's
/// rates, readiness runs. KPW (2026-12-02): approval only gives lines their store share - no material request, no purchase order
/// (the purchase order is one click afterwards). Returns each approved line's supply plan.</summary>
public sealed record ApproveProductionRequestCommand(Guid Id) : ICommand<IReadOnlyList<LineSupplyPlan>>;

public sealed record ProductionRequestSummary(
    Guid Id, string Number, Guid KitchenId, string? KitchenNameAr, Guid SeasonId, string? SeasonNameAr, Guid? SponsorSupplierId, DateOnly RequestedOn,
    DateOnly? PeriodFrom, DateOnly? PeriodTo, string Status, int LineCount, int PlannedServings, int ProducedServings, DateTime CreatedAtUtc,
    string NameAr = "", Guid? SupplierId = null);

public sealed record ProductionLineSummary(
    Guid Id, string Number, Guid RequestId, Guid MealId, string? MealNameAr, Guid? MealPlanId, Guid? OperationalPlanId, string? OperationalPlanNumber,
    Guid? SponsorSupplierId, Guid RecipeVersionId, string? RecipeVersionCode, int PlannedServings, int ProducedServings, int OpenServings,
    DateOnly PlannedDate, string Status, string? ClosedReason, decimal? EstCost, decimal? EstPerServing, DateOnly? EstReadyDate, DateTime? ApprovedAtUtc,
    int RunCount, string? NameAr = null, string? RequestNameAr = null, string? StoredStatus = null, bool IsShort = false)
{
    /// <summary>The line's own name, else its meal's name - what every screen shows before the number.</summary>
    public string? DisplayNameAr => NameAr ?? MealNameAr;
}

public sealed record ProductionRequestDetail(ProductionRequestSummary Request, Guid? ResponsibleEmployeeId, string? Notes, IReadOnlyList<ProductionLineSummary> Lines);

public sealed record GetProductionRequestsQuery(Guid? KitchenId, Guid? SeasonId, string? Status, string? Search = null) : IQuery<IReadOnlyList<ProductionRequestSummary>>;

public sealed record GetProductionRequestQuery(Guid Id) : IQuery<ProductionRequestDetail>;

public sealed record LineIngredientItem(
    Guid ItemId, string? ItemNameAr, decimal PlannedPerServing, decimal PlannedTotal, bool IsExtra, Guid? ExtraId, bool ChargeToOverhead,
    decimal Received, decimal FromShared, decimal Returned, decimal Consumed, decimal Wasted, decimal Released, decimal ReceiptCancelled, decimal Retained,
    decimal Pending);

public sealed record LineMovementItem(
    Guid Id, Guid ItemId, string Kind, decimal Qty, decimal? Value, Guid? InvDocumentId, string? InvDocumentNumber, string? SourceType, Guid? SourceId, DateTime AtUtc);

public sealed record LineStatusItem(string? FromStatus, string ToStatus, string? Note, Guid? EmployeeId, DateTime AtUtc);

public sealed record ProductionLineDetail(
    ProductionLineSummary Line, string RequestNumber, Guid KitchenId, Guid SeasonId, IReadOnlyList<LineIngredientItem> Ingredients,
    IReadOnlyList<MaterialRequestSummary> MaterialRequests, IReadOnlyList<LineMovementItem> Movements, IReadOnlyList<LineStatusItem> History);

public sealed record GetProductionLineQuery(Guid Id) : IQuery<ProductionLineDetail>;

/// <summary>KW2: the lines list (kitchen scope, newest planned date first). With no <c>Page</c> it answers the newest 500
/// (X-Total-Count = every match); K-R0 adds the optional 0-based page pair (RV6). <c>Status</c> is one status or a comma list;
/// <c>Search</c> matches the line number or the meal name. <c>EstCost</c>/<c>EstPerServing</c> null without Kitchen.Costing.View.</summary>
public sealed record GetProductionLinesQuery(
    Guid? KitchenId, Guid? SeasonId, Guid? MealId, string? Status, DateOnly? From, DateOnly? To,
    int? Page = null, int? PageSize = null, string? Search = null) : IQuery<IReadOnlyList<ProductionLineSummary>>;

/// <summary>K-R0: the status chips' counts for the lines list - the list's own filters except its status (RD2 rule).</summary>
public sealed record GetProductionLineFacetsQuery(GetProductionLinesQuery Filter) : IQuery<ProductionLineFacets>;

public sealed record ProductionLineFacets(int Total, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Facets);

/// <summary>K-R0 (dashboard B): the production board of one kitchen for a day. Open lines planned on or before the date plus
/// the lines that finished that day, each in a lane, with material coverage (retained ÷ what the open servings need, the lowest
/// ingredient, 0..100; null when the line is not approved or needs nothing); and the meal batches that expire within 24 hours.</summary>
public sealed record GetKitchenBoardQuery(Guid? KitchenId, DateOnly? Date) : IQuery<KitchenBoard>;

public sealed record KitchenBoardCard(ProductionLineSummary Line, string Lane, int? CoveragePercent, int MissingItems);

public sealed record KitchenBoardBatch(
    Guid Id, string Number, Guid MealId, string? MealNameAr, int Remaining, DateTime UseByUtc, decimal HoursLeft);

public sealed record KitchenBoard(
    DateOnly Date, Guid? KitchenId, IReadOnlyList<KitchenBoardCard> Cards, IReadOnlyList<KitchenBoardBatch> ExpiringBatches,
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

/// <summary>SU-2..SU-4: one material request for the line - KD-8: what the kitchen store lacks is bought (a Draft PO through the
/// outbox); nothing is taken from a main warehouse. <see cref="SourceWarehouseId"/> and <see cref="Purchase"/> are ignored
/// (kept so older clients still bind).</summary>
public sealed record RequestLineMaterialsCommand(Guid LineId, Guid? SourceWarehouseId, bool Purchase, DateOnly? RequestedDeliveryDate, string? Notes)
    : ICommand<MaterialRequestSummary>;

public sealed record RequestLineMaterialsRequest(Guid? SourceWarehouseId = null, bool Purchase = true, DateOnly? RequestedDeliveryDate = null, string? Notes = null);

/// <summary>The same for every approved open line of the request (lines with nothing to ask are skipped).</summary>
public sealed record RequestRequestMaterialsCommand(Guid RequestId, Guid? SourceWarehouseId, bool Purchase, DateOnly? RequestedDeliveryDate, string? Notes)
    : ICommand<IReadOnlyList<MaterialRequestSummary>>;

/// <summary>KPW (owner decision 3): buy what the chosen approved lines still lack - a purchase-only material request per line
/// pointing at the purchase order (which production line each PO line is for). <see cref="PurchaseOrderId"/> appends to an
/// existing Draft PO of the kitchen store; otherwise a new Draft PO. 409 <c>Supply.NothingToBuy</c> when nothing is left.</summary>
public sealed record CreateRequestPurchaseOrderCommand(Guid RequestId, IReadOnlyList<Guid>? LineIds, Guid? SupplierId, Guid? PurchaseOrderId)
    : ICommand<RequestPurchaseResult>;

public sealed record CreateRequestPurchaseOrderRequest(IReadOnlyList<Guid>? LineIds = null, Guid? SupplierId = null, Guid? PurchaseOrderId = null);

public sealed record RequestPurchaseLine(Guid LineId, string LineNumber, Guid ItemId, decimal Quantity);

public sealed record RequestPurchaseResult(Guid PurchaseOrderId, bool Appended, DateOnly? RequestedDeliveryDate, IReadOnlyList<RequestPurchaseLine> Lines);

public sealed record MaterialRequestLineItem(
    Guid ItemId, string? ItemNameAr, decimal TransferQty, decimal ReceivedQty, decimal PurchaseQty, decimal PurchaseReceivedQty);

public sealed record MaterialRequestSummary(
    Guid Id, string Number, Guid KitchenId, Guid SeasonId, Guid? LineId, string? LineNumber, Guid SourceWarehouseId, DateOnly NeededBy, string Status,
    Guid? TransferDocumentId, string? TransferDocumentNumber, string? TransferStatus, Guid? PurchaseOrderId, string? PurchaseOrderNumber,
    string? PurchaseOrderStatus, DateOnly? RequestedDeliveryDate, string? RejectReason, DateTime? SubmittedAtUtc, IReadOnlyList<MaterialRequestLineItem> Lines);

public sealed record GetMaterialRequestsQuery(Guid? KitchenId, Guid? SeasonId, Guid? LineId, string? Status) : IQuery<IReadOnlyList<MaterialRequestSummary>>;

public sealed record GetMaterialRequestQuery(Guid Id) : IQuery<MaterialRequestSummary>;

/// <summary>SU-3: cancel a request whose transfer has not been dispatched (its ST Draft is soft-deleted).</summary>
public sealed record CancelMaterialRequestCommand(Guid Id, string? Reason) : ICommand;

/// <summary>SU-2: the kitchen receives an InTransit transfer into its store; the received quantities (default: as sent) are
/// attributed to the request's line (SU-6); a shortfall needs a reason (V3 two-step receive).</summary>
public sealed record ReceiveKitchenTransferCommand(Guid DocumentId, IReadOnlyList<ReceiveTransferLine>? Lines, string? ShortfallReason)
    : ICommand<ReceiveTransferResult>;

public sealed record ReceiveTransferLine(Guid DocumentLineId, decimal ReceivedQty);

/// <summary>KD-4: the kitchen receives a sent purchase order into its store - the quantity (in the PO line's unit) and the real
/// price per that unit per PO line; the file (PDF / JPG / PNG ≤ 10 MB) is the supplier's invoice or delivery note.</summary>
public sealed record ReceiveKitchenPurchaseCommand(
    Guid PurchaseOrderId, IReadOnlyList<ReceivePurchaseLine> Lines, string? Notes, byte[]? FileContent, string? FileName, bool FileTooLarge)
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
public sealed record GetKitchenTransfersQuery(Guid? KitchenId, Guid? LineId) : IQuery<IReadOnlyList<KitchenTransferItem>>;

public sealed record KitchenTransferItem(
    Guid DocumentId, string Number, string Status, Guid? SourceWarehouseId, Guid MaterialRequestId, string MaterialRequestNumber, Guid? LineId,
    string? LineNumber, DateTime? DispatchedAtUtc, DateTime? ReceivedAtUtc, string? ShortfallReason, IReadOnlyList<ReceivedTransferItem> Lines);

/// <summary>Plan §C.6 "/store": per item - the store balance, what lines hold (attributed), shared, and in transit to the store.</summary>
public sealed record GetKitchenStoreQuery(Guid KitchenId) : IQuery<KitchenStoreView>;

/// <summary>K-R3 (store A): one item's line movements in a kitchen store, newest first (at most 200).</summary>
public sealed record GetKitchenStoreItemQuery(Guid KitchenId, Guid ItemId) : IQuery<KitchenStoreItemMovements>;

public sealed record KitchenStoreItemMovements(Guid KitchenId, Guid ItemId, string? ItemNameAr, IReadOnlyList<KitchenStoreItemMovement> Movements);

/// <summary><c>Kind</c> is the movement's name (Received, FromShared, Returned, Consumed, Wasted, Released, ReceiptCancelled);
/// <c>Value</c> is null without <c>Kitchen.Costing.View</c>.</summary>
public sealed record KitchenStoreItemMovement(DateTime AtUtc, Guid LineId, string? LineNumber, string Kind, decimal Qty, decimal? Value, string? DocumentNumber);

public sealed record KitchenStoreView(Guid KitchenId, Guid? StoreWarehouseId, string? StoreNameAr, IReadOnlyList<KitchenStoreItem> Items);

public sealed record KitchenStoreItem(Guid ItemId, string? ItemNameAr, decimal Qty, decimal? Rate, decimal? Value, decimal Attributed, decimal Shared, decimal InTransit);

// ---------------------------------------------------------------- extras (BRD §10.4, FR-017 on lines)

/// <summary>EX-1/EX-2: preview the value and its effect on the line's cost per serving.</summary>
public sealed record PreviewProductionExtraQuery(Guid LineId, Guid ItemId, decimal Quantity) : IQuery<ProductionExtraPreview>;

public sealed record ProductionExtraPreview(
    Guid LineId, Guid ItemId, decimal Quantity, decimal? UnitValue, decimal? Value, decimal? EstCost, decimal? EstPerServing, decimal? NewPerServing,
    bool ApprovalRequired, decimal ApprovalLimit, decimal ApprovalPercent);

public sealed record CreateProductionExtraCommand(
    Guid LineId, Guid ItemId, decimal Quantity, string Kind, string ReasonCategory, string ReasonText, string Charge) : ICommand<ProductionExtraCreated>;

public sealed record ProductionExtraCreated(Guid Id, string Number, string Status);

public sealed record ApproveProductionExtraCommand(Guid Id, string? Note) : ICommand;

public sealed record RejectProductionExtraCommand(Guid Id, string? Note) : ICommand;

public sealed record CancelProductionExtraCommand(Guid Id, string? Reason) : ICommand;

public sealed record ExtraNoteRequest(string? Note);

public sealed record GetProductionExtrasQuery(Guid? KitchenId, Guid? LineId, string? Status) : IQuery<IReadOnlyList<ProductionExtraSummary>>;

/// <summary>EX-6: <see cref="SuggestRecipeUpdate"/> = the same meal and item had 3+ approved extras in the last 30 days.</summary>
public sealed record ProductionExtraSummary(
    Guid Id, string Number, Guid KitchenId, Guid LineId, string? LineNumber, Guid MealId, string? MealNameAr, Guid ItemId, string? ItemNameAr,
    string Kind, decimal Quantity, string ReasonCategory, string ReasonText, string Charge, decimal? EstimatedValue, bool ApprovalRequired, string Status,
    Guid RequestedByEmployeeId, DateTime RequestedAtUtc, Guid? DecidedByEmployeeId, DateTime? DecidedAtUtc, string? DecisionNote, bool CanApprove,
    bool SuggestRecipeUpdate, bool Cancellable);

public sealed record GetProductionExtraQuery(Guid Id) : IQuery<ProductionExtraSummary>;

/// <summary>KW2/AF-K4: the bell badge. <see cref="PendingApproval"/> = pending extras the caller may approve (approver scope, never
/// the caller's own); <see cref="PendingMine"/> = the caller's own pending requests in their kitchen scope.</summary>
public sealed record ProductionExtraBadge(int PendingApproval, int PendingMine);

public sealed record GetProductionExtraBadgeQuery : IQuery<ProductionExtraBadge>;

// ---------------------------------------------------------------- KD-1: materials of a whole request (before or after approval)

/// <summary>KD-1: one warehouse's share of an item (available = balance − what kitchens' transfer requests still wait to
/// dispatch from it; <see cref="Take"/> = what this request would take from it, largest warehouse first).</summary>
public sealed record RequestMaterialWarehouse(Guid WarehouseId, string WarehouseNameAr, decimal Available, decimal Take);

/// <summary>KD-1, one item of a production request: needed (the request's open lines), already covered (consumed, retained or on
/// its way), free in the kitchen store (after the lines approved before), available in the warehouses, to transfer, to buy, and
/// its price. <see cref="PriceSource"/> is <c>Override</c> («معدّل»), <c>Stock</c> («مخزون» - the V3 moving-average rate),
/// <c>Estimate</c> («تقديري» - the catalogue / last receipt estimate) or <c>None</c>. Money is null without Kitchen.Costing.View.</summary>
/// <remarks>KPW (2026-12-02): <see cref="Available"/> = «المتاح في مخزن المطبخ» (consumed + held + free store stock given to the
/// request's lines, counted once across the batch), <see cref="OnOrder"/> = «في أمر شراء», <see cref="ToBuy"/> = «المطلوب شراؤه»
/// (<see cref="Needed"/> − available − on order, never below 0).</remarks>
public sealed record RequestMaterialItem(
    Guid ItemId, string? ItemNameAr, decimal Needed, decimal Covered, decimal FromStore, decimal InWarehouses, decimal FromWarehouses, decimal ToBuy,
    decimal? UnitPrice, string PriceSource, decimal? Value, decimal? ToBuyValue, IReadOnlyList<RequestMaterialWarehouse> Warehouses,
    decimal Available = 0, decimal OnOrder = 0);

/// <summary>KPW: the four figures of one item of one line.</summary>
public sealed record RequestMaterialLineItem(Guid ItemId, string? ItemNameAr, decimal Needed, decimal Available, decimal OnOrder, decimal ToBuy);

/// <summary>KPW: one open line of the request (a meal of a batch) and its items.</summary>
public sealed record RequestMaterialLine(
    Guid LineId, string Number, Guid MealId, string? MealNameAr, string? DisplayNameAr, string Status, int PlannedServings,
    IReadOnlyList<RequestMaterialLineItem> Items);

public sealed record RequestMaterials(
    Guid RequestId, string Number, Guid? StoreWarehouseId, bool HasDraftLines, IReadOnlyList<RequestMaterialItem> Items, decimal? TotalValue,
    decimal? ToBuyValue, IReadOnlyList<RequestMaterialLine>? Lines = null);

public sealed record GetRequestMaterialsQuery(Guid RequestId) : IQuery<RequestMaterials>;

// KD-5: the request's own price per item (costing only) and its cost sheet (live while open, frozen once every line closed).
public sealed record SetRequestPriceRequest(decimal Price, string? Note);
public sealed record OtherCostRequest(Guid? LineId, string NameAr, decimal UnitAmount, decimal Quantity, string? Note);

public sealed record SetRequestPriceCommand(Guid RequestId, Guid ItemId, decimal Price, string? Note) : ICommand;

public sealed record RemoveRequestPriceCommand(Guid RequestId, Guid ItemId) : ICommand;

/// <summary>KD-5: one item of the cost sheet. <c>PriceSource</c>: Override (the request's own price), Invoice (the rate of the
/// purchase receipts that brought it for this request), Stock (the V3 value it left the store at), None.</summary>
public sealed record CostSheetItem(
    Guid ItemId, string? ItemNameAr, decimal QtyUsed, decimal? UnitPrice, string PriceSource, decimal? Value, decimal? StockValue, string? Note);

/// <summary>KD-5 + KOC: one meal of the sheet. <c>Cost</c> = <c>MaterialsCost</c> + <c>OtherCost</c> (its line costs and its share of the
/// request-wide ones).</summary>
public sealed record CostSheetMeal(Guid MealId, string? MealNameAr, int Servings, decimal? Cost, decimal? CostPerServing)
{
    public decimal? MaterialsCost { get; init; }

    public decimal? OtherCost { get; init; }
}

/// <summary>KOC: one «تكلفة أخرى» as the sheet counts it. <c>MealId</c> null = shared across the meals.</summary>
public sealed record CostSheetOtherCost(Guid Id, string NameAr, Guid? LineId, Guid? MealId, decimal? Total);

/// <summary>KD-5 + KOC. <c>TotalCost</c> = <c>MaterialsCost</c> + <c>OtherCostsTotal</c>. The other costs are always read live, also
/// on a frozen sheet (a labour cost is often entered after production).</summary>
public sealed record RequestCostSheet(
    Guid RequestId, string Number, bool IsFrozen, DateTime? FrozenAtUtc, IReadOnlyList<CostSheetItem> Items, IReadOnlyList<CostSheetMeal> Meals,
    decimal? TotalCost, int TotalServings, decimal? CostPerServing)
{
    public decimal? MaterialsCost { get; init; }

    public decimal? OtherCostsTotal { get; init; }

    public IReadOnlyList<CostSheetOtherCost>? OtherCosts { get; init; }
}

/// <summary>KOC: a «تكلفة أخرى» of a production request, paid from the Kitchen fund. <c>PaymentStatus</c>: Recording (the Finance draft
/// is still being created), Draft, PendingApproval, Approved, Rejected, Cancelled, Reversed. Money null without
/// <c>Kitchen.Costing.View</c>.</summary>
public sealed record RequestOtherCost(
    Guid Id, Guid? LineId, string? LineNumber, string? LineNameAr, string NameAr, decimal? UnitAmount, decimal Quantity, decimal? Total, string? Note,
    Guid ExpenseId, string? ExpenseNumber, string PaymentStatus, bool PaymentNeedsReview, Guid? ByEmployeeId, DateTime AtUtc);

public sealed record GetRequestOtherCostsQuery(Guid RequestId) : IQuery<IReadOnlyList<RequestOtherCost>>;

public sealed record AddRequestOtherCostCommand(Guid RequestId, Guid? LineId, string NameAr, decimal UnitAmount, decimal Quantity, string? Note)
    : ICommand<Guid>;

public sealed record UpdateRequestOtherCostCommand(
    Guid RequestId, Guid CostId, Guid? LineId, string NameAr, decimal UnitAmount, decimal Quantity, string? Note) : ICommand;

public sealed record RemoveRequestOtherCostCommand(Guid RequestId, Guid CostId, string? Reason) : ICommand;

/// <summary>KPW: the other costs of one production line (<c>/production-lines/{id}/other-costs</c>) - the request's costs on that line.</summary>
public sealed record GetLineOtherCostsQuery(Guid LineId) : IQuery<IReadOnlyList<RequestOtherCost>>;

public sealed record AddLineOtherCostCommand(Guid LineId, string NameAr, decimal UnitAmount, decimal Quantity, string? Note) : ICommand<Guid>;

public sealed record UpdateLineOtherCostCommand(Guid LineId, Guid CostId, string NameAr, decimal UnitAmount, decimal Quantity, string? Note) : ICommand;

public sealed record RemoveLineOtherCostCommand(Guid LineId, Guid CostId, string? Reason) : ICommand;

/// <summary>KPW: the body of a line's other cost (the line is the route's).</summary>
public sealed record LineOtherCostRequest(string NameAr, decimal UnitAmount, decimal Quantity, string? Note);

/// <summary>KOC: names used before (the add window's suggestions), most used first.</summary>
public sealed record GetOtherCostNamesQuery(Guid? KitchenId, string? Search) : IQuery<IReadOnlyList<string>>;

public sealed record GetRequestCostSheetQuery(Guid RequestId) : IQuery<RequestCostSheet>;

/// <summary>KD-6: the Kitchen fund as the kitchen sees it (read from Finance). <c>Configured</c> false = no active fund of kind
/// Kitchen exists (every other field null / 0). <c>SeasonId</c> is the season "spent" covers (the kitchen's Active season when
/// none was named; null = no season, so nothing is counted as spent).</summary>
public sealed record KitchenFundSummary(
    bool Configured, Guid? FundId, string? FundNameAr, bool IsActive, int AccountCount, decimal Balance,
    decimal PendingExpenses, int PendingCount, int NeedsReviewCount, Guid? SeasonId, decimal SpentInSeason, int SpentCount);

public sealed record GetKitchenFundQuery(Guid KitchenId, Guid? SeasonId) : IQuery<KitchenFundSummary>;

/// <summary>KD-6: one event of a production request's timeline. <c>Kind</c>: RequestCreated, LineStatus, MaterialRequest,
/// TransferReceived, PurchaseOrderCreated, PurchaseOrderKitchenApproved, PurchaseOrderSent, PurchaseOrderReceived,
/// PurchaseReceipt, Run, Expense, ExpenseApproved, CostSheetFrozen. <c>Amount</c> is null without Kitchen.Costing.View.</summary>
public sealed record RequestTimelineEvent(
    DateTime AtUtc, string Kind, string TitleAr, string? Number, Guid? DocumentId, string? LineNumber, decimal? Amount, string? Note)
{
    /// <summary>The line's name (its own, else its meal's) - shown instead of <c>LineNumber</c>.</summary>
    public string? LineNameAr { get; init; }
}

public sealed record RequestTimeline(Guid RequestId, string Number, IReadOnlyList<RequestTimelineEvent> Events, string NameAr = "");

public sealed record GetRequestTimelineQuery(Guid RequestId) : IQuery<RequestTimeline>;

/// <summary>Line names by id (≤ 150): its own name, else its meal's, and its request's name - so a screen shows names, never codes.</summary>
public sealed record GetProductionLineNamesQuery(IReadOnlyList<Guid> Ids) : IQuery<IReadOnlyList<ProductionLineName>>;

public sealed record ProductionLineName(Guid Id, string Number, string? NameAr, Guid RequestId, string? RequestNameAr);
