using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;
using Kitchen.Contracts.Costing;

namespace Kitchen.Contracts.Reports;

// SE-A3 (R1, §4): the production cost report - any order; IsFinal once Produced or Cancelled.
// FIX-2 (D2): every money field is nullable - null unless the caller holds Kitchen.Costing.View (FIX-5: MealCost too).
// Redacted on read (CostVisibility).

public sealed record ProductionReportHeader(
    Guid OrderId, string OrderNumber, Guid? PlanId, string? PlanNumber, Guid MealId, string MealNameAr, Guid KitchenId, string KitchenNameAr,
    Guid? SeasonId, string? SeasonNameAr, Guid? SponsorSupplierId, string? SponsorNameAr, DateOnly? PlannedDate, DateOnly? ProductionDate,
    string Status, bool IsFinal);

public sealed record WasteByReason(string Reason, decimal Quantity);

/// <summary>§2: servings requested → whole batches (ceil) → servings produced; then distributed / wasted / remaining.</summary>
public sealed record ProductionReportQuantities(
    int ServingsRequested, int YieldServings, decimal Batches, decimal? ServingsProduced, decimal Distributed, decimal Wasted,
    IReadOnlyList<WasteByReason> WastedByReason, decimal? Remaining);

/// <summary><see cref="BatchNumber"/> is the display label: the untracked implicit batch (stored <c>(none)</c>) reads
/// «بدون دفعة» (API-POLISH, mapped on read).</summary>
public sealed record ConsumedBatch(
    Guid BatchId, string BatchNumber, Guid? SupplierId, string? SupplierNameAr, DateOnly? ExpiryDate, decimal Quantity, decimal? UnitValue);

/// <summary>§3: variance = actual − planned; the batches consumed (FEFO) with their supplier or donor.</summary>
public sealed record ProductionReportIngredient(
    Guid ProductId, string ProductNameAr, string? UnitNameAr, decimal RecipeQtyPerYield, decimal Planned, decimal Actual,
    decimal Variance, decimal? VariancePercent, IReadOnlyList<ConsumedBatch> Batches);

/// <summary>§4 per product. <see cref="EstimateSource"/>: Catalogue | LastReceipt | None («بلا سعر»). FIX-2 (B3): for a
/// produced order the estimate is the one frozen on its consumption rows at produce (<see cref="IsFrozen"/>).</summary>
public sealed record ProductionReportCostLine(
    Guid ProductId, string ProductNameAr, decimal ValuedQty, decimal? ValuedCost, decimal UnvaluedQty, decimal? EstimatedUnitCost,
    string EstimateSource, decimal? EstimatedValue, bool IsFrozen = false);

/// <summary>§4. <see cref="IsSnapshot"/>: the totals are the F7 values taken at produce (a produced order); otherwise
/// they are computed now.</summary>
/// <summary>KX (FR-017.10, C4): <see cref="RecipeMaterialsCost"/> + <see cref="ExtrasChargedCost"/> =
/// <see cref="EstimatedFullCost"/> on an order produced with extras; <see cref="ExtrasOverheadCost"/> is outside it (and outside
/// every line). All three are null and omitted from the JSON on an order without extras, so an older R1 reads byte for byte as
/// before (R4).</summary>
public sealed record ProductionReportCost(
    IReadOnlyList<ProductionReportCostLine> Lines, decimal? ValuedCost, decimal UnvaluedQty, decimal? EstimatedUnvaluedValue, decimal? EstimatedFullCost,
    decimal? CostPerServingActual, decimal? CostPerServingFull, int NoPriceCount, bool IsSnapshot,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? RecipeMaterialsCost = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? ExtrasChargedCost = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? ExtrasOverheadCost = null);

/// <summary>§5: one purchase-order line - FIX-2 (B1/B2), for THIS order's share of the line
/// (<see cref="ShareQuantity"/> of <see cref="Quantity"/>; the whole line only when the purchase order has no share rows at
/// all - pre-FIX-2 data, <c>ProductionReportMoney.WholePurchaseOrder</c>; since FIX-4 M3 an order on a PO with shares always
/// has its own row, 0 included): <see cref="Budgeted"/> = share × estimate;
/// <see cref="ActualValue"/> = valued received qty (share) × actual unit value; <see cref="Variance"/> = valued received qty
/// (share) × (actual − estimate) - never ordered × estimate against received × actual (PO 10 @ 12, receive 5 @ 13 → +5).
/// <see cref="EstimatedValue"/> = <see cref="Budgeted"/> and <see cref="Difference"/> = <see cref="Variance"/> (kept names).
/// <see cref="Quantity"/> / <see cref="Received"/> are the whole line's.</summary>
public sealed record ProductionReportMoneyLine(
    Guid PurchaseOrderId, string PurchaseOrderNumber, Guid ProductId, string ProductNameAr, decimal Quantity, decimal Received,
    decimal? EstimatedUnitCost, decimal? EstimatedValue, decimal? ActualUnitValue, decimal? ActualValue, decimal? Difference,
    decimal? ShareQuantity = null, decimal? ValuedQuantity = null, decimal? Budgeted = null, decimal? Variance = null);

/// <summary>§5. <see cref="MoneyStillNeeded"/> = the not-yet-received quantities × their estimate - for this order's share
/// (FIX-2 B2). <see cref="WholePurchaseOrder"/>: the purchase order has no share rows at all (pre-FIX-2 data - FIX-4 M3),
/// so the whole purchase order is shown.</summary>
public sealed record ProductionReportMoney(
    IReadOnlyList<ProductionReportMoneyLine> Lines, decimal? EstimatedTotal, decimal? ActualTotal, decimal? Difference, decimal? MoneyStillNeeded,
    bool WholePurchaseOrder = false);

/// <summary>§6 one step. <see cref="Kind"/>: Status | RequestSubmitted | DeliveryIssued | DeliveryReceived | PurchaseSent |
/// PurchaseReceived. <see cref="Note"/> (Status rows only): the system note in Arabic - the stored literal (<c>created</c>,
/// <c>materials in</c>, <c>migrated</c>, …) is mapped on read (API-POLISH).</summary>
public sealed record ProductionTimelineEvent(
    DateTime AtUtc, string Kind, string? Reference, string? FromStatus, string? ToStatus, Guid? EmployeeId, string? EmployeeNameAr, string? Note);

/// <summary>§6: durations in hours (2 dp); null when a step hasn't happened. FIX-2 (B4): "created" is the order's own
/// <c>CreatedAtUtc</c>; an order whose only history is the row SE-A2's migration wrote has
/// <see cref="TimelineIncomplete"/> = true and null durations.</summary>
public sealed record ProductionReportTime(
    IReadOnlyList<ProductionTimelineEvent> Events, decimal? MaterialsLeadTimeHours, decimal? PurchaseLeadTimeHours, decimal? WaitToCookHours,
    decimal? TotalHours, decimal? ShelfLifeHours, DateTime? ProducedAtUtc, DateTime? UseByUtc, bool TimelineIncomplete = false);

public sealed record PersonRef(Guid Id, string NameAr);

/// <summary>§7: who released, received, produced; the kitchen staff on the season.</summary>
public sealed record ProductionReportPeople(
    PersonRef? ReleasedBy, IReadOnlyList<PersonRef> ReceivedBy, PersonRef? ProducedBy, PersonRef? CancelledBy, IReadOnlyList<PersonRef> SeasonStaff);

public sealed record DocumentRef(Guid Id, string Number, string Kind, string? Status);

/// <summary>§8: every document the order touched.</summary>
public sealed record ProductionReportDocuments(
    IReadOnlyList<DocumentRef> Requests, IReadOnlyList<DocumentRef> Deliveries, IReadOnlyList<DocumentRef> PurchaseOrders,
    IReadOnlyList<DocumentRef> Receipts, DocumentRef? MealBatch, IReadOnlyList<DocumentRef> Distributions);

/// <summary>FIX-5: <see cref="MealCost"/> is the cost of one meal in this batch - the same result as
/// <c>GET /api/production-orders/{id}/meal-cost</c> (it replaced MC-A1's section 4b and MC-A2's 4c quote comparison). Null
/// without <c>Kitchen.Costing.View</c> (D2).</summary>
public sealed record ProductionReport(
    ProductionReportHeader Header, ProductionReportQuantities Quantities, IReadOnlyList<ProductionReportIngredient> Ingredients,
    ProductionReportCost Cost, ProductionReportMoney Money, ProductionReportTime Time, ProductionReportPeople People,
    ProductionReportDocuments Documents, MealCost? MealCost = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ProductionReportExtra>? Extras = null);

/// <summary>KX (FR-017.15): R1's extras section - every extra on the order, any status, by number. Null (and absent from
/// the JSON, R4) when the order has none. <see cref="EstimatedValue"/> is null without <c>Kitchen.Costing.View</c>.
/// Enum values travel as names (Kind, Reason, Charge, Status, SourceStatus).</summary>
public sealed record ProductionReportExtra(
    Guid Id, string Number, Guid ProductId, string ProductNameAr, string? UnitNameAr, string Kind, decimal Quantity,
    string Reason, string ReasonText, string Charge, decimal FromKitchenQty, decimal FromStoreQty, decimal ToPurchaseQty,
    decimal? EstimatedValue, string Status, string? SourceStatus, string? PurchaseOrderNumber);

public sealed record GetProductionReportQuery(Guid OrderId) : IQuery<ProductionReport>;

/// <summary>R1 plan-level: one row per order, and the same money/cost/quantity sections summed.</summary>
/// <summary>FIX-2 (B2): each row carries its order's share of the purchase order; the plan totals count each purchase
/// order once, so the rows add up to them. FIX-4 (m4): <c>WholePurchaseOrder</c> - the row shows the whole PO (its PO has
/// no share rows at all, pre-FIX-2 data). FIX-5: <c>BatchMoney</c> / <c>MoneyPerMeal</c> = the order's meal cost (used batch
/// money - the override if set), <c>BatchMoneyEdited</c> = an override is set; both money fields null without Costing.View.</summary>
public sealed record ProductionPlanReportRow(
    Guid OrderId, string OrderNumber, string MealNameAr, string Status, int ServingsRequested, decimal? ServingsProduced,
    decimal? ValuedCost, decimal? EstimatedFullCost, decimal? MoneyEstimated, decimal? MoneyActual, decimal? MoneyStillNeeded,
    bool WholePurchaseOrder = false, decimal? BatchMoney = null, decimal? MoneyPerMeal = null, bool BatchMoneyEdited = false);

public sealed record ProductionPlanReport(
    Guid PlanId, string PlanNumber, string KitchenNameAr, string? SeasonNameAr, DateOnly PlanDate, string Status, bool IsFinal,
    IReadOnlyList<ProductionPlanReportRow> Orders, int ServingsRequested, decimal ServingsProduced, decimal Distributed, decimal Wasted,
    decimal? ValuedCost, decimal? EstimatedFullCost, decimal? MoneyEstimated, decimal? MoneyActual, decimal? MoneyStillNeeded);

public sealed record GetProductionPlanReportQuery(Guid PlanId) : IQuery<ProductionPlanReport>;
