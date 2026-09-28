using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

// SE-A3 (R1, §4): the production cost report - any order; IsFinal once Produced or Cancelled.

public sealed record ProductionReportHeader(
    Guid OrderId, string OrderNumber, Guid? PlanId, string? PlanNumber, Guid MealId, string MealNameAr, Guid KitchenId, string KitchenNameAr,
    Guid? SeasonId, string? SeasonNameAr, Guid? SponsorSupplierId, string? SponsorNameAr, DateOnly? PlannedDate, DateOnly? ProductionDate,
    string Status, bool IsFinal);

public sealed record WasteByReason(string Reason, decimal Quantity);

/// <summary>§2: servings requested → whole batches (ceil) → servings produced; then distributed / wasted / remaining.</summary>
public sealed record ProductionReportQuantities(
    int ServingsRequested, int YieldServings, decimal Batches, decimal? ServingsProduced, decimal Distributed, decimal Wasted,
    IReadOnlyList<WasteByReason> WastedByReason, decimal? Remaining);

public sealed record ConsumedBatch(
    Guid BatchId, string BatchNumber, Guid? SupplierId, string? SupplierNameAr, DateOnly? ExpiryDate, decimal Quantity, decimal? UnitValue);

/// <summary>§3: variance = actual − planned; the batches consumed (FEFO) with their supplier or donor.</summary>
public sealed record ProductionReportIngredient(
    Guid ProductId, string ProductNameAr, string? UnitNameAr, decimal RecipeQtyPerYield, decimal Planned, decimal Actual,
    decimal Variance, decimal? VariancePercent, IReadOnlyList<ConsumedBatch> Batches);

/// <summary>§4 per product. <see cref="EstimateSource"/>: Catalogue | LastReceipt | None («بلا سعر»).</summary>
public sealed record ProductionReportCostLine(
    Guid ProductId, string ProductNameAr, decimal ValuedQty, decimal ValuedCost, decimal UnvaluedQty, decimal? EstimatedUnitCost,
    string EstimateSource, decimal EstimatedValue);

/// <summary>§4. <see cref="IsSnapshot"/>: the totals are the F7 values taken at produce (a produced order); otherwise
/// they are computed now.</summary>
public sealed record ProductionReportCost(
    IReadOnlyList<ProductionReportCostLine> Lines, decimal ValuedCost, decimal UnvaluedQty, decimal EstimatedUnvaluedValue, decimal EstimatedFullCost,
    decimal? CostPerServingActual, decimal? CostPerServingFull, int NoPriceCount, bool IsSnapshot);

/// <summary>§5: one purchase-order line - estimated vs actual (receipt) value.</summary>
public sealed record ProductionReportMoneyLine(
    Guid PurchaseOrderId, string PurchaseOrderNumber, Guid ProductId, string ProductNameAr, decimal Quantity, decimal Received,
    decimal? EstimatedUnitCost, decimal? EstimatedValue, decimal? ActualUnitValue, decimal? ActualValue, decimal? Difference);

/// <summary>§5. <see cref="MoneyStillNeeded"/> = the not-yet-received quantities × their estimate.</summary>
public sealed record ProductionReportMoney(
    IReadOnlyList<ProductionReportMoneyLine> Lines, decimal EstimatedTotal, decimal ActualTotal, decimal Difference, decimal MoneyStillNeeded);

/// <summary>§6 one step. <see cref="Kind"/>: Status | RequestSubmitted | DeliveryIssued | DeliveryReceived | PurchaseSent |
/// PurchaseReceived.</summary>
public sealed record ProductionTimelineEvent(
    DateTime AtUtc, string Kind, string? Reference, string? FromStatus, string? ToStatus, Guid? EmployeeId, string? EmployeeNameAr, string? Note);

/// <summary>§6: durations in hours (2 dp); null when a step hasn't happened.</summary>
public sealed record ProductionReportTime(
    IReadOnlyList<ProductionTimelineEvent> Events, decimal? MaterialsLeadTimeHours, decimal? PurchaseLeadTimeHours, decimal? WaitToCookHours,
    decimal? TotalHours, decimal? ShelfLifeHours, DateTime? ProducedAtUtc, DateTime? UseByUtc);

public sealed record PersonRef(Guid Id, string NameAr);

/// <summary>§7: who released, received, produced; the kitchen staff on the season.</summary>
public sealed record ProductionReportPeople(
    PersonRef? ReleasedBy, IReadOnlyList<PersonRef> ReceivedBy, PersonRef? ProducedBy, PersonRef? CancelledBy, IReadOnlyList<PersonRef> SeasonStaff);

public sealed record DocumentRef(Guid Id, string Number, string Kind, string? Status);

/// <summary>§8: every document the order touched.</summary>
public sealed record ProductionReportDocuments(
    IReadOnlyList<DocumentRef> Requests, IReadOnlyList<DocumentRef> Deliveries, IReadOnlyList<DocumentRef> PurchaseOrders,
    IReadOnlyList<DocumentRef> Receipts, DocumentRef? MealBatch, IReadOnlyList<DocumentRef> Distributions);

/// <summary>MC-A1 (§2, 4b.1): one ingredient of ONE meal (one serving) - recipe qty per meal (qty per yield ÷ yield),
/// actual qty per meal (used ÷ servings produced), and money per meal (actual valued, and the full estimate).</summary>
public sealed record ProductionReportPerMealLine(
    Guid ProductId, string ProductNameAr, string? UnitNameAr, decimal RecipeQtyPerMeal, decimal? ActualQtyPerMeal,
    decimal? MoneyPerMealActual, decimal? MoneyPerMealFull, string PriceSource);

/// <summary>MC-A1 (§2, 4b.2): the same for one recipe batch (× yield), the batch count, and the extra servings cooked
/// because of rounding.</summary>
public sealed record ProductionReportBatchBlock(
    int Batches, int YieldServings, int ServingsRequested, decimal? ServingsProduced, decimal? ExtraServings,
    IReadOnlyList<ProductionReportPerMealLine> Lines, decimal ExtrasPerBatch, decimal? BatchTotalActual, decimal? BatchTotalFull);

/// <summary>MC-A1 (§2, R1 section 4b «تكلفة الوجبة الواحدة») - the headline (C6), shown above the order totals.
/// <see cref="IngredientsPerMealAr"/> is the per-meal quantity list as text; <see cref="Coverage"/> is Full or Partial
/// (<see cref="UnpricedCount"/> ingredients without a price). Actuals are null until the order is produced.</summary>
public sealed record ProductionReportPerMeal(
    IReadOnlyList<ProductionReportPerMealLine> Lines, decimal ExtrasPerMeal, decimal? MealTotalActual, decimal? MealTotalFull,
    string IngredientsPerMealAr, decimal? StandardPerMeal, DateOnly? StandardAsOf, decimal? DifferenceVsStandard, decimal? DifferencePercent,
    int UnpricedCount, string Coverage, ProductionReportBatchBlock Batch);

/// <summary>MC-A2 (R1 section 4c «مقارنة بعرض التبرع»): the order came from a donation quote - quoted vs actual per meal
/// first, then in total (actual = the full estimate incl. extras; null until produced).</summary>
public sealed record ProductionReportQuoteComparison(
    Guid QuoteId, string QuoteNumber, int QuotedServings, decimal QuotedPerMeal, decimal? ActualPerMeal, decimal? DifferencePerMeal,
    decimal QuotedTotal, decimal? ActualTotal, decimal? DifferenceTotal, decimal? AgreedAmount);

/// <summary>MC-A1 appended <see cref="PerMeal"/> (section 4b); MC-A2 appended <see cref="Quote"/> (section 4c).</summary>
public sealed record ProductionReport(
    ProductionReportHeader Header, ProductionReportQuantities Quantities, IReadOnlyList<ProductionReportIngredient> Ingredients,
    ProductionReportCost Cost, ProductionReportMoney Money, ProductionReportTime Time, ProductionReportPeople People,
    ProductionReportDocuments Documents, ProductionReportPerMeal? PerMeal = null, ProductionReportQuoteComparison? Quote = null);

public sealed record GetProductionReportQuery(Guid OrderId) : IQuery<ProductionReport>;

/// <summary>R1 plan-level: one row per order, and the same money/cost/quantity sections summed.</summary>
public sealed record ProductionPlanReportRow(
    Guid OrderId, string OrderNumber, string MealNameAr, string Status, int ServingsRequested, decimal? ServingsProduced,
    decimal ValuedCost, decimal EstimatedFullCost, decimal MoneyEstimated, decimal MoneyActual, decimal MoneyStillNeeded);

public sealed record ProductionPlanReport(
    Guid PlanId, string PlanNumber, string KitchenNameAr, string? SeasonNameAr, DateOnly PlanDate, string Status, bool IsFinal,
    IReadOnlyList<ProductionPlanReportRow> Orders, int ServingsRequested, decimal ServingsProduced, decimal Distributed, decimal Wasted,
    decimal ValuedCost, decimal EstimatedFullCost, decimal MoneyEstimated, decimal MoneyActual, decimal MoneyStillNeeded);

public sealed record GetProductionPlanReportQuery(Guid PlanId) : IQuery<ProductionPlanReport>;
