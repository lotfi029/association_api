using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

// KV2-K10 (BRD §15): the kitchen reports; production rework (D15): fund and warehouse filters, no kitchen or season. Every money field is null without Kitchen.Costing.View (redacted on read, never in a
// stored snapshot). Row reports page optionally (RV6: no page = the whole list, the total in X-Total-Count). RP-1 is
// /api/kitchen/seasons/{id}/planning, RP-2 /api/kitchen/operational-plans, RP-11 /api/kitchen/schedule, RP-12 the line card and
// RP-16 /api/kitchen/deletion-log - those routes exist already and are not duplicated here.

/// <summary>The common filter (production rework, D15): the line's fund and warehouse, meal, and a date range on the report's own
/// date.</summary>
public interface IKitchenReportQuery
{
    Guid? FundId { get; }
    Guid? WarehouseId { get; }
    Guid? MealId { get; }
    DateOnly? From { get; }
    DateOnly? To { get; }
    int? Page { get; }
    int? PageSize { get; }
}

/// <summary>RP-5: per line - estimated vs actual, waste, extras and overhead extras, transit loss, cost per serving.</summary>
public sealed record ProductionCostRow(
    Guid LineId, string Number, Guid MealId, string? MealNameAr, string Status, DateOnly PlannedDate, int PlannedServings, int ProducedServings,
    decimal? EstCost, decimal? EstPerServing, decimal? ActualCost, decimal? ActualPerServing, decimal? WasteCost, decimal? ExtrasCost, decimal? OverheadExtras,
    decimal? Variance, decimal? MaterialsCost = null, decimal? OtherCost = null);

public sealed record GetProductionCostReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<ProductionCostRow>>, IKitchenReportQuery;

/// <summary>RP-6: per line and material - received, from shared, returned, net issued, consumed, wasted, released, retained.</summary>
public sealed record MaterialsReconciliationRow(
    Guid LineId, string LineNumber, Guid MealId, string? MealNameAr, Guid ItemId, string? ItemNameAr, decimal Planned, decimal Received,
    decimal FromShared, decimal Returned, decimal NetIssued, decimal Consumed, decimal Wasted, decimal Released, decimal Retained);

public sealed record GetMaterialsReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<MaterialsReconciliationRow>>, IKitchenReportQuery;

/// <summary>RP-7: planned vs actual dates, run hours, servings per hour, delay in days (first run after the planned date).</summary>
public sealed record ProductionTimeRow(
    Guid LineId, string Number, Guid MealId, string? MealNameAr, string Status, DateOnly PlannedDate, DateOnly? EstReadyDate, DateTime? FirstRunAtUtc,
    DateTime? LastRunAtUtc, int RunCount, decimal Hours, int ProducedServings, decimal? ServingsPerHour, int? DelayDays);

public sealed record GetProductionTimeReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<ProductionTimeRow>>, IKitchenReportQuery;

/// <summary>RP-8: per meal - produced, distributed, wasted, remaining (MB-8 holds per row); then the split by destination / mode and by sponsor.</summary>
public sealed record DistributionMealRow(Guid MealId, string? MealNameAr, int Produced, int Distributed, int Wasted, int Remaining);

public sealed record DistributionDestinationRow(
    string Mode, Guid? DestinationId, string? DestinationNameAr, string? DestinationType, Guid MealId, string? MealNameAr, int Distributions, int Dispatched, int Delivered,
    int Families);

public sealed record DistributionSponsorRow(Guid? SponsorSupplierId, string? SponsorNameAr, Guid MealId, string? MealNameAr, int Produced, int Distributed, int Wasted);

public sealed record DistributionReport(
    IReadOnlyList<DistributionMealRow> ByMeal, IReadOnlyList<DistributionDestinationRow> ByDestination, IReadOnlyList<DistributionSponsorRow> BySponsor);

public sealed record GetDistributionReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<DistributionReport>, IKitchenReportQuery;

/// <summary>RP-9: batches with servings left that expire within the window (or have expired), and the servings lost to expiry.</summary>
public sealed record ExpiryBatchRow(
    Guid BatchId, string Number, Guid MealId, string? MealNameAr, Guid ProductionLineId, int Produced, int Remaining, DateTime UseByUtc, bool IsExpired,
    decimal? Value);

public sealed record ExpiryLossRow(Guid MealId, string? MealNameAr, int Servings, decimal? Value);

public sealed record ExpiryReport(int WithinHours, IReadOnlyList<ExpiryBatchRow> Batches, IReadOnlyList<ExpiryLossRow> Losses);

public sealed record GetExpiryReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, int? WithinHours) : IQuery<ExpiryReport>;

/// <summary>RP-14: across closed lines (Produced / ClosedShort with production) - min, servings-weighted average and max cost per
/// serving, against the recipe estimate (the lines' frozen estimates, servings-weighted).</summary>
public sealed record CostPerServingRow(
    Guid MealId, string? MealNameAr, int Lines, int Servings, decimal? Min, decimal? Average, decimal? Max, decimal? Estimate, decimal? Variance);

public sealed record GetCostPerServingReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<CostPerServingRow>>, IKitchenReportQuery;

/// <summary>V5: the kitchen's transfers - sent, received and the transit loss at the dispatch rate («فاقد نقل»).</summary>
public sealed record TransferReportRow(
    Guid DocumentId, string Number, string Status, Guid? LineId, string? LineNumber, Guid ItemId, string? ItemNameAr, decimal Sent, decimal Received,
    decimal TransitLoss, decimal? TransitLossValue, string? ShortfallReason, DateTime? ReceivedAtUtc);

public sealed record GetTransfersReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<TransferReportRow>>, IKitchenReportQuery;

/// <summary>D15: the production report for a date range (replaces the season report) - production, distribution, waste, the
/// materials reconciliation and the sponsors of the lines planned in the range, narrowed by the line's fund and warehouse.</summary>
public sealed record ProductionPeriodProduction(int Lines, int Runs, int Planned, int Produced, decimal? Cost, decimal? CostPerServing, decimal? WasteCost, decimal? TransitLossValue,
    decimal? MaterialsCost = null, decimal? OtherCost = null);

public sealed record ProductionPeriodMeals(int Produced, int Distributed, int Wasted, int Remaining, int ExpiredWaste);

public sealed record ProductionPeriodMaterial(
    Guid ItemId, string? ItemNameAr, decimal Received, decimal FromShared, decimal Returned, decimal NetIssued, decimal Consumed, decimal Wasted, decimal Released,
    decimal Retained, decimal? ConsumedValue);

/// <summary>One line sponsor in the range.</summary>
public sealed record ProductionPeriodSponsor(Guid SupplierId, string? SupplierNameAr, int Lines, int Planned, int Produced, int Distributed, decimal? Cost);

public sealed record ProductionPeriodReport(
    DateOnly From, DateOnly To, Guid? FundId, Guid? WarehouseId,
    ProductionPeriodProduction Production, ProductionPeriodMeals Meals, IReadOnlyList<ProductionPeriodMaterial> Materials, IReadOnlyList<ProductionPeriodSponsor> Sponsors);

public sealed record GetProductionPeriodReportQuery(DateOnly From, DateOnly To, Guid? FundId, Guid? WarehouseId, Guid? SponsorSupplierId = null) : IQuery<ProductionPeriodReport>;

/// <summary>The kitchen dashboard: today's work and the last 30 days at a glance (production rework: no seasons). J (R5): <c>PlannedServingsToday</c> = the
/// planned servings of the lines planned for today (not cancelled); <c>DistributedServingsToday</c> = servings that left batches
/// today (the meal ledger's net Distributed rows). Appended.</summary>
public sealed record KitchenDashboardLineCount(string Status, int Count);

public sealed record KitchenDashboard(
    Guid? WarehouseId, IReadOnlyList<KitchenDashboardLineCount> LinesByStatus, int ProducedToday, int ProducedLast30Days, int PlannedLast30Days,
    int ServingsOnHand, int BatchesExpiringIn24h, int ExpiredServingsOnHand, int OpenMaterialRequests, int TransfersToReceive,
    int DistributionsOpen, int PendingExtras, decimal? CostLast30Days, decimal? CostPerServingLast30Days,
    int PlannedServingsToday = 0, int DistributedServingsToday = 0);

public sealed record GetKitchenDashboardQuery(Guid? WarehouseId) : IQuery<KitchenDashboard>;

/// <summary>KW2/AF-K1: one sponsor's kitchen footprint for the sponsor profile. <see cref="Lines"/> is null without
/// Kitchen.Production.View. Lines are the latest 20 by planned date; totals cover all.</summary>
public sealed record SponsorKitchenLine(
    Guid LineId, string Number, Guid MealId, string? MealNameAr, int PlannedServings, int ProducedServings, string Status, DateOnly PlannedDate);

public sealed record SponsorKitchenTotals(int LineCount, int PlannedServings, int ProducedServings, int ServingsDistributed);

public sealed record SponsorKitchenSummary(
    Guid SupplierId, SponsorKitchenTotals? Totals, IReadOnlyList<SponsorKitchenLine>? Lines, SponsorMealsReceived? Received = null);

/// <summary>MSP: the meals the sponsor received himself (Sponsor-mode distributions with a line naming him). Null without
/// <c>Kitchen.MealDistributions.View</c>. Servings = delivered on a Delivered distribution, else requested.</summary>
public sealed record SponsorMealsReceived(int DistributionCount, int ServingsDelivered, int ServingsOpen, IReadOnlyList<SponsorReceivedDistribution> Latest);

public sealed record SponsorReceivedDistribution(
    Guid Id, string Number, string Status, DateOnly PlannedDate, DateOnly? ActualDate, int Servings);

public sealed record GetSponsorKitchenSummaryQuery(Guid SupplierId) : IQuery<SponsorKitchenSummary>;
