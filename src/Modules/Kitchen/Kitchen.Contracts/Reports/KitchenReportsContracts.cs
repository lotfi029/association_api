using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

/// <summary>KDR (2026-12-11): <c>GET /api/kitchen/reports/overview?from&amp;to&amp;groupBy</c> - «تقارير المطبخ», every insight on one
/// period. Same period rules as <see cref="GetKitchenHomeQuery"/> (it reads the home for the shared figures). No charts: numbers, lists
/// and per-period rows only.</summary>
public sealed record GetKitchenReportsOverviewQuery(DateOnly? From, DateOnly? To, string? GroupBy) : IQuery<KitchenReportsOverview>;

/// <summary>KDR: the reports page. <see cref="Home"/> carries the KPIs, lines by status, ready meals and recipients; the rest are the
/// report's own sections. Money is null without Kitchen.Costing.View (<see cref="Cost"/> entirely). <see cref="Sponsors"/> = each
/// sponsor's lines planned in the period.</summary>
public sealed record KitchenReportsOverview(
    DateOnly From, DateOnly To, string GroupBy, DateOnly PreviousFrom, DateOnly PreviousTo,
    KitchenHome Home,
    IReadOnlyList<KitchenReportNote> Notes,
    IReadOnlyList<KitchenReportPeriod> Periods,
    KitchenReportProduction Production,
    KitchenReportCost? Cost,
    KitchenReportMaterials Materials,
    KitchenReportPurchases Purchases,
    KitchenReportMeals Meals,
    IReadOnlyList<KitchenReportSponsor> Sponsors);

/// <summary>A note for the period: <c>Severity</c> = <c>Urgent</c> | <c>Follow</c> | <c>Info</c>; <c>Section</c> = the page section it
/// points at (<c>lines</c>, <c>meals</c>, <c>purchases</c>, <c>costs</c>).</summary>
public sealed record KitchenReportNote(string Kind, string Severity, string TextAr, string Section);

/// <summary>One row per unit of the grouping. <c>Partial</c> = the row does not cover its whole unit (the period starts or ends inside
/// it) - «فترة جزئية».</summary>
public sealed record KitchenReportPeriod(
    DateOnly From, DateOnly To, bool Partial, int Planned, int Produced, int Distributed, decimal? CostPerServing);

public sealed record KitchenReportProduction(
    int Planned, int Produced, decimal? PlanPercent, int Distributed, decimal? DistributedPercent,
    int LateCount, IReadOnlyList<KitchenReportLateLine> Late);

/// <summary>An open line (not produced, closed short or cancelled) whose planned date has passed.</summary>
public sealed record KitchenReportLateLine(
    Guid LineId, string Number, string? DisplayNameAr, DateOnly PlannedDate, string Status, int PlannedServings, int ProducedServings, int DaysLate);

/// <summary>Money for the period (Kitchen.Costing.View only). <c>PerMeal</c> / <c>PreviousPerMeal</c> are the batches' cost per meal by
/// production date - the same figure as the home's KPI.</summary>
public sealed record KitchenReportCost(
    decimal? PerMeal, decimal? PreviousPerMeal, decimal? ChangePercent, decimal? Target, decimal Total,
    IReadOnlyList<KitchenReportCostPart> Parts, IReadOnlyList<KitchenReportOverEstimate> OverEstimate);

/// <summary><c>Part</c> = <c>Recipe</c> | <c>Extras</c> | <c>Labour</c> | <c>Gas</c> | <c>Other</c>.</summary>
public sealed record KitchenReportCostPart(string Part, string LabelAr, decimal Value, decimal? Percent);

/// <summary>A line whose cost per meal is above its estimate. <c>Partial</c> = still producing (not finished).</summary>
public sealed record KitchenReportOverEstimate(
    Guid LineId, string Number, string? DisplayNameAr, decimal Estimated, decimal Actual, decimal OverPercent, bool Partial);

/// <summary>The period's materials. <see cref="StoreValueNow"/> is NOT a figure of the period: it is the value of the stock in every
/// kitchen warehouse («مخازن المطبخ») at the moment of the read, whatever the dates - the sum of the values of
/// <c>GET /api/kitchen/reports/store-stock</c>. Null without Kitchen.Costing.View.</summary>
public sealed record KitchenReportMaterials(
    IReadOnlyList<KitchenReportItem> TopConsumed, decimal? ConsumedValue,
    decimal WastedQty, decimal? WastedValue, int WriteOffs, decimal? WriteOffValue, int Returns, decimal? ReturnValue,
    int LeftoverLines, IReadOnlyList<KitchenReportLeftover> Leftovers, decimal? StoreValueNow);

public sealed record KitchenReportItem(Guid ItemId, string? NameAr, string? UnitNameAr, decimal Qty, decimal? Value, int Lines);

public sealed record KitchenReportLeftover(Guid LineId, string Number, Guid ItemId, string? NameAr, string? UnitNameAr, decimal Qty);

/// <summary>Open kitchen purchase orders (any open status) and what the period received.</summary>
public sealed record KitchenReportPurchases(
    int Open, int Drafts, IReadOnlyList<KitchenReportPurchaseOrder> Orders, decimal? ReceivedValue, int ReceivedOrders);

/// <summary><see cref="LineId"/> is the line <see cref="LineNumber"/> names (the first by number when the order serves several); both
/// are null for an order typed by hand.</summary>
public sealed record KitchenReportPurchaseOrder(
    Guid Id, string Number, string Status, string StatusAr, int DaysOpen, string? LineNumber, decimal? RemainingValue, Guid? LineId);

/// <summary><see cref="WastedValue"/> = the money value of the meals wasted in the period, the sum of the values of
/// <c>GET /api/kitchen/reports/meal-waste</c> for the same dates; null without Kitchen.Costing.View.</summary>
public sealed record KitchenReportMeals(
    int Delivered, int OpenDistributions, int Wasted, int MovedToWarehouse, int OnHand, int Expiring, int ExpiredNotWrittenOff,
    IReadOnlyList<KitchenReportBatch> Batches, decimal? WastedValue, int ExpiringHours);

/// <summary>A meal batch that expires within the hours of the setting or has expired with servings left.</summary>
public sealed record KitchenReportBatch(
    Guid BatchId, string Number, string? MealNameAr, int Remaining, DateTime UseByUtc, bool Expired, Guid MealId);

/// <summary>One sponsor's lines in the period, the sponsor's row of <c>GET /api/kitchen/reports/production</c> for the same dates: the
/// lines PLANNED in the period (a cancelled one only if it had produced), the meals those lines produced and their full cost
/// (materials + other costs). Lines with no sponsor are not here. <see cref="Cost"/> is null without Kitchen.Costing.View.</summary>
public sealed record KitchenReportSponsor(Guid SupplierId, string? SupplierNameAr, int Lines, int Produced, decimal? Cost);
