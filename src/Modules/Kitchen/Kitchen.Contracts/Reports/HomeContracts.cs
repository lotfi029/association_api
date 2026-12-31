using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

/// <summary>KL-A4 (2026-12-05): <c>GET /api/kitchen/home?from&amp;to&amp;groupBy</c> - the kitchen home on one period picked by the user.
/// No warehouse and no kitchen: every production line. Defaults: <c>to</c> = today, <c>from</c> = <c>to</c> − 29, <c>groupBy</c> =
/// <c>week</c>; a future <c>to</c> is read as today; the period is at most 3 years (1096 days). <c>groupBy</c>: <c>day</c> | <c>week</c>
/// (Saturday to Friday) | <c>month</c> | <c>year</c> - one bar per unit, clamped to the period.</summary>
public sealed record GetKitchenHomeQuery(DateOnly? From, DateOnly? To, string? GroupBy) : IQuery<KitchenHome>;

/// <summary>KL-A4: the kitchen home. Money (<see cref="KitchenHomeKpis.CostPerServing"/>, each bucket's cost, <see cref="LineCosts"/>)
/// is null without Kitchen.Costing.View. <see cref="ReadyMeals"/> is as of now; everything else covers the period.</summary>
public sealed record KitchenHome(
    DateOnly From, DateOnly To, string GroupBy, KitchenHomeKpis Kpis, IReadOnlyList<KitchenDashboardLineCount> LinesByStatus,
    IReadOnlyList<KitchenHomeBucket> Series, decimal? MealCostTarget, KitchenHomeLineCosts? LineCosts, KitchenHomeReadyMeals ReadyMeals,
    IReadOnlyList<KitchenHomeRecipient> DistributedByRecipient, IReadOnlyList<KitchenHomeInsight> Insights);

/// <summary>One figure and its comparison: <see cref="Previous"/> is the same weekday a week earlier for a day figure, the previous
/// period of the same length for a period figure; <see cref="ChangePercent"/> is null when <see cref="Previous"/> is 0 or unknown.</summary>
public sealed record KitchenHomeKpi(decimal Value, decimal? Previous, decimal? ChangePercent);

/// <summary>The "today" figures are for the period's last day (<c>to</c>). <see cref="CostPerServing"/> = the meal batches produced in
/// the period, each at its materials unit cost + its line's other costs per produced serving, weighted by servings; null without
/// Kitchen.Costing.View or when nothing produced has a cost. <see cref="ProducedToday"/> = the runs that ended that day, whatever day
/// their line was planned for; <see cref="ProducedOfPlannedToday"/> = the servings produced so far, on any day, from the lines
/// <see cref="PlannedToday"/> counts (planned for that day, not cancelled).</summary>
public sealed record KitchenHomeKpis(
    KitchenHomeKpi PlannedToday, KitchenHomeKpi ProducedToday, KitchenHomeKpi DistributedToday, KitchenHomeKpi PlannedInPeriod,
    KitchenHomeKpi ProducedInPeriod, KitchenHomeKpi DistributedInPeriod, KitchenHomeKpi? CostPerServing,
    KitchenHomeKpi? ProducedOfPlannedToday = null);

/// <summary>One bar of the period chart: planned servings (lines planned in the bar, not cancelled), produced (runs that ended in it),
/// distributed (net servings that left meal batches in it), and the cost of one meal of the batches produced in it.</summary>
public sealed record KitchenHomeBucket(DateOnly From, DateOnly To, int Planned, int Produced, int Distributed, decimal? CostPerServing);

/// <summary>The production lines planned in the period (not cancelled) with their cost. A line that has produced reads its actual
/// cost (materials + extras + other costs) ÷ produced servings; one that has not reads its estimate + other costs ÷ planned servings,
/// <see cref="KitchenHomeLineCost.Estimated"/> true («تقديري»). <see cref="Lines"/> holds at most 500 rows (newest planned date
/// first); <see cref="LineCount"/>, <see cref="Total"/>, <see cref="Servings"/> and <see cref="PerServing"/> cover every line.</summary>
public sealed record KitchenHomeLineCosts(IReadOnlyList<KitchenHomeLineCost> Lines, int LineCount, decimal Total, int Servings, decimal? PerServing);

public sealed record KitchenHomeLineCost(
    Guid LineId, string Number, string? DisplayNameAr, DateOnly PlannedDate, string Status, int Servings, decimal Materials, decimal Other,
    decimal Total, decimal? PerServing, bool Estimated, bool Partial = false);

/// <summary>Ready meals as of now. <see cref="Warnings"/> = the batches that expire within <see cref="ExpiringHours"/>, soonest first (at most 5);
/// <see cref="ExpiredServings"/> = servings past their use-by not written off yet.</summary>
public sealed record KitchenHomeReadyMeals(
    int ServingsOnHand, int BatchesExpiring, int ServingsExpiring, int ExpiredServings, int OpenDistributions,
    IReadOnlyList<KitchenHomeExpiryWarning> Warnings, int ExpiringHours);

public sealed record KitchenHomeExpiryWarning(Guid BatchId, string Number, Guid MealId, string? MealNameAr, int Remaining, DateTime UseByUtc);

/// <summary>The servings distributed in the period by who received them. <see cref="Mode"/>: <c>Beneficiaries</c> | <c>Bulk</c> («عام») |
/// <c>Sponsor</c> | <c>Other</c>.</summary>
public sealed record KitchenHomeRecipient(string Mode, string LabelAr, int Servings);

/// <summary>One sentence the home shows (at most 3, most severe first). Severity: <c>Danger</c> | <c>Warning</c> | <c>Info</c> |
/// <c>Good</c>. <see cref="Action"/> names the page the web opens (<c>lines</c>, <c>meals</c>, <c>costs</c>), or null.</summary>
public sealed record KitchenHomeInsight(string Kind, string Severity, string TextAr, string? Action);

/// <summary>KH: <c>GET /api/kitchen/decisions</c> - what needs the caller's decision, each kind only to who can act on it.
/// At most 20 rows, most severe first; <see cref="Total"/> counts every row.</summary>
public sealed record GetKitchenDecisionsQuery : IQuery<KitchenDecisions>;

public sealed record KitchenDecisions(int Total, IReadOnlyList<KitchenDecision> Items);

/// <summary>One question. <see cref="Key"/> changes when the facts change (the web hides a dismissed key until then).
/// <see cref="Actions"/> are codes the web turns into buttons: <c>distribute</c>, <c>waste</c>, <c>buy</c>, <c>openLine</c>,
/// <c>openPurchaseOrder</c>, <c>receive</c>, <c>finish</c>.</summary>
public sealed record KitchenDecision(
    string Kind, string Severity, string TitleAr, string DetailAr, string Key, Guid? EntityId, string? EntityNumber,
    IReadOnlyList<string> Actions);
