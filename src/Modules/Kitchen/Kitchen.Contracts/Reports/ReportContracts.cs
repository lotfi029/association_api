using BuildingBlocks.Messaging;
using Kitchen.Contracts.Planning;
using Kitchen.Contracts.Seasons;

namespace Kitchen.Contracts.Reports;

// KV2-K10 (BRD §15): the kitchen reports. Every money field is null without Kitchen.Costing.View (redacted on read, never in a
// stored snapshot). Row reports page optionally (RV6: no page = the whole list, the total in X-Total-Count). RP-1 is
// /api/kitchen/seasons/{id}/planning, RP-2 /api/kitchen/operational-plans, RP-11 /api/kitchen/schedule, RP-12 the line card and
// RP-16 /api/kitchen/deletion-log - those routes exist already and are not duplicated here.

/// <summary>The common filter: kitchen, season, meal, and a date range on the report's own date.</summary>
public interface IKitchenReportQuery
{
    Guid? KitchenId { get; }
    Guid? SeasonId { get; }
    Guid? MealId { get; }
    DateOnly? From { get; }
    DateOnly? To { get; }
    int? Page { get; }
    int? PageSize { get; }
}

/// <summary>RP-3: missed servings by meal, plan and reason.</summary>
public sealed record MissedReportRow(
    Guid PlanId, string PlanNumber, string PlanNameAr, Guid SeasonId, Guid MealId, string? MealNameAr, DateOnly FromDate, DateOnly ToDate, DateOnly? EndedOn,
    int Planned, int Actual, int Missed, string Reason, string? ReasonText);

public sealed record GetMissedReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<MissedReportRow>>, IKitchenReportQuery;

/// <summary>RP-4: every change to meal-plan targets and operational plans, newest first.</summary>
public sealed record PlanningHistoryRow(
    string Kind, Guid RefId, string? Number, Guid MealId, string? MealNameAr, DateTime AtUtc, Guid? EmployeeId, string Action, string? FromStatus,
    string? ToStatus, int? OldTarget, int? NewTarget, string? Note);

public sealed record GetPlanningHistoryReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<PlanningHistoryRow>>, IKitchenReportQuery;

/// <summary>RP-5: per line - estimated vs actual, waste, extras and overhead extras, transit loss, cost per serving.</summary>
public sealed record ProductionCostRow(
    Guid LineId, string Number, Guid SeasonId, Guid MealId, string? MealNameAr, string Status, DateOnly PlannedDate, int PlannedServings, int ProducedServings,
    decimal? EstCost, decimal? EstPerServing, decimal? ActualCost, decimal? ActualPerServing, decimal? WasteCost, decimal? ExtrasCost, decimal? OverheadExtras,
    decimal? Variance, decimal? MaterialsCost = null, decimal? OtherCost = null);

public sealed record GetProductionCostReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<ProductionCostRow>>, IKitchenReportQuery;

/// <summary>RP-6: per line and material - received, from shared, returned, net issued, consumed, wasted, released, retained.</summary>
public sealed record MaterialsReconciliationRow(
    Guid LineId, string LineNumber, Guid SeasonId, Guid MealId, string? MealNameAr, Guid ItemId, string? ItemNameAr, decimal Planned, decimal Received,
    decimal FromShared, decimal Returned, decimal NetIssued, decimal Consumed, decimal Wasted, decimal Released, decimal Retained);

public sealed record GetMaterialsReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<MaterialsReconciliationRow>>, IKitchenReportQuery;

/// <summary>RP-7: planned vs actual dates, run hours, servings per hour, delay in days (first run after the planned date).</summary>
public sealed record ProductionTimeRow(
    Guid LineId, string Number, Guid MealId, string? MealNameAr, string Status, DateOnly PlannedDate, DateOnly? EstReadyDate, DateTime? FirstRunAtUtc,
    DateTime? LastRunAtUtc, int RunCount, decimal Hours, int ProducedServings, decimal? ServingsPerHour, int? DelayDays);

public sealed record GetProductionTimeReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<ProductionTimeRow>>, IKitchenReportQuery;

/// <summary>RP-8: per meal - produced, distributed, wasted, remaining (MB-8 holds per row); then the split by destination / mode and by sponsor.</summary>
public sealed record DistributionMealRow(Guid MealId, string? MealNameAr, int Produced, int Distributed, int Wasted, int Remaining);

public sealed record DistributionDestinationRow(
    string Mode, Guid? DestinationId, string? DestinationNameAr, string? DestinationType, Guid MealId, string? MealNameAr, int Distributions, int Dispatched, int Delivered,
    int Families);

public sealed record DistributionSponsorRow(Guid? SponsorSupplierId, string? SponsorNameAr, Guid MealId, string? MealNameAr, int Produced, int Distributed, int Wasted);

public sealed record DistributionReport(
    IReadOnlyList<DistributionMealRow> ByMeal, IReadOnlyList<DistributionDestinationRow> ByDestination, IReadOnlyList<DistributionSponsorRow> BySponsor);

public sealed record GetDistributionReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<DistributionReport>, IKitchenReportQuery;

/// <summary>RP-9: batches with servings left that expire within the window (or have expired), and the servings lost to expiry.</summary>
public sealed record ExpiryBatchRow(
    Guid BatchId, string Number, Guid MealId, string? MealNameAr, Guid ProductionLineId, int Produced, int Remaining, DateTime UseByUtc, bool IsExpired,
    decimal? Value);

public sealed record ExpiryLossRow(Guid MealId, string? MealNameAr, int Servings, decimal? Value);

public sealed record ExpiryReport(int WithinHours, IReadOnlyList<ExpiryBatchRow> Batches, IReadOnlyList<ExpiryLossRow> Losses);

public sealed record GetExpiryReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, int? WithinHours) : IQuery<ExpiryReport>;

/// <summary>RP-13: each request with its lines.</summary>
public sealed record RequestReportLine(
    Guid LineId, string Number, Guid MealId, string? MealNameAr, string Status, DateOnly PlannedDate, int PlannedServings, int ProducedServings, int OverUnder,
    DateTime? FirstRunAtUtc, DateTime? LastRunAtUtc, decimal? ActualPerServing, decimal? WasteCost);

public sealed record RequestReportRow(
    Guid RequestId, string Number, Guid SeasonId, DateOnly RequestedOn, string Status, int PlannedServings, int ProducedServings, int OverUnder,
    decimal? ActualCost, decimal? ActualPerServing, decimal? WasteCost, IReadOnlyList<RequestReportLine> Lines);

public sealed record GetRequestsReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<RequestReportRow>>, IKitchenReportQuery;

/// <summary>RP-14: across closed lines (Produced / ClosedShort with production) - min, servings-weighted average and max cost per
/// serving, against the recipe estimate (the lines' frozen estimates, servings-weighted).</summary>
public sealed record CostPerServingRow(
    Guid MealId, string? MealNameAr, int Lines, int Servings, decimal? Min, decimal? Average, decimal? Max, decimal? Estimate, decimal? Variance);

public sealed record GetCostPerServingReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<CostPerServingRow>>, IKitchenReportQuery;

/// <summary>V5: the kitchen's transfers - sent, received and the transit loss at the dispatch rate («فاقد نقل»).</summary>
public sealed record TransferReportRow(
    Guid DocumentId, string Number, string Status, Guid? LineId, string? LineNumber, Guid ItemId, string? ItemNameAr, decimal Sent, decimal Received,
    decimal TransitLoss, decimal? TransitLossValue, string? ShortfallReason, DateTime? ReceivedAtUtc);

public sealed record GetTransfersReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<TransferReportRow>>, IKitchenReportQuery;

/// <summary>R2 / RP-10 + RP-15: the season report - planning (targets, achievement, missed), production, distribution, waste,
/// the materials reconciliation and the sponsors. Frozen at close (<see cref="Frozen"/>); a D8 delete inside the closed season marks
/// the frozen copy stale and the report is then rebuilt live (<see cref="Stale"/>).</summary>
public sealed record SeasonReportProduction(int Lines, int Runs, int Planned, int Produced, decimal? Cost, decimal? CostPerServing, decimal? WasteCost, decimal? TransitLossValue,
    decimal? MaterialsCost = null, decimal? OtherCost = null);

public sealed record SeasonReportMeals(int Produced, int Distributed, int Wasted, int Remaining, int ExpiredWaste);

public sealed record SeasonReportMaterial(
    Guid ItemId, string? ItemNameAr, decimal Received, decimal FromShared, decimal Returned, decimal NetIssued, decimal Consumed, decimal Wasted, decimal Released,
    decimal Retained, decimal? ConsumedValue);

public sealed record SeasonReport(
    Guid SeasonId, string SeasonCode, string SeasonNameAr, Guid KitchenId, string? KitchenNameAr, string Status, DateOnly StartDate, DateOnly EndDate,
    DateTime? ClosedAtUtc, Guid? CarryOverToSeasonId, SeasonPlanTotals Planning, IReadOnlyList<MealPlanSummary> MealPlans, IReadOnlyList<MissedByReason> MissedByReason,
    SeasonReportProduction Production, SeasonReportMeals Meals, IReadOnlyList<SeasonReportMaterial> Materials, IReadOnlyList<SeasonSponsorItem> Sponsors,
    bool Frozen, DateTime? FrozenAtUtc, bool Stale);

public sealed record GetSeasonReportQuery(Guid SeasonId) : IQuery<SeasonReport>;

/// <summary>The kitchen dashboard: today's work and the active season at a glance. J (R5): <c>PlannedServingsToday</c> = the
/// planned servings of the lines planned for today (not cancelled); <c>DistributedServingsToday</c> = servings that left batches
/// today (the meal ledger's net Distributed rows). Appended.</summary>
public sealed record KitchenDashboardLineCount(string Status, int Count);

public sealed record KitchenDashboard(
    Guid? KitchenId, int ActiveSeasons, IReadOnlyList<KitchenDashboardLineCount> LinesByStatus, int ProducedToday, int ProducedThisSeason, int PlannedThisSeason,
    int MissedThisSeason, int ServingsOnHand, int BatchesExpiringIn24h, int ExpiredServingsOnHand, int OpenMaterialRequests, int TransfersToReceive,
    int DistributionsOpen, int PendingExtras, int PlansEndingIn3Days, decimal? CostThisSeason, decimal? CostPerServingThisSeason,
    int PlannedServingsToday = 0, int DistributedServingsToday = 0);

public sealed record GetKitchenDashboardQuery(Guid? KitchenId) : IQuery<KitchenDashboard>;

/// <summary>KW2/AF-K1: one sponsor's kitchen footprint for the sponsor profile. <see cref="Lines"/> is null without
/// Kitchen.Production.View, <see cref="Seasons"/> null without Kitchen.Seasons.View; both are narrowed by the caller's kitchen
/// scope. <c>PledgedAmount</c> is null without Kitchen.Costing.View. Lines are the latest 20 by planned date; totals cover all.</summary>
public sealed record SponsorKitchenLine(
    Guid LineId, string Number, Guid KitchenId, string? KitchenNameAr, Guid MealId, string? MealNameAr, int PlannedServings, int ProducedServings,
    string Status, DateOnly PlannedDate);

public sealed record SponsorKitchenSeason(
    Guid SponsorId, Guid SeasonId, string SeasonCode, string SeasonNameAr, Guid KitchenId, string? KitchenNameAr, string SeasonStatus, string Role,
    string? ContributionAr, decimal? PledgedAmount, bool IsActive);

public sealed record SponsorKitchenTotals(int LineCount, int PlannedServings, int ProducedServings, int ServingsDistributed);

public sealed record SponsorKitchenSummary(
    Guid SupplierId, SponsorKitchenTotals? Totals, IReadOnlyList<SponsorKitchenLine>? Lines, IReadOnlyList<SponsorKitchenSeason>? Seasons);

public sealed record GetSponsorKitchenSummaryQuery(Guid SupplierId) : IQuery<SponsorKitchenSummary>;
