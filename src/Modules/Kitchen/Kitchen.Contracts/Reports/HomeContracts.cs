using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

/// <summary>KH: <c>GET /api/kitchen/home?kitchenId&amp;date</c> - the kitchen home (charts, figures, insights). No kitchen = every kitchen in
/// the caller's scope (no fund then); no date = today. A future date is read as today.</summary>
public sealed record GetKitchenHomeQuery(Guid? KitchenId, DateOnly? Date) : IQuery<KitchenHome>;

/// <summary>KH: the kitchen home. <see cref="Dashboard"/> is the dashboard route's own figures for <see cref="Date"/> (one builder).
/// <see cref="MealCost"/> and <see cref="Fund"/> are null without Kitchen.Costing.View; <see cref="Fund"/> also with no kitchen named.</summary>
public sealed record KitchenHome(
    Guid? KitchenId, DateOnly Date, KitchenDashboard Dashboard, KitchenHomeKpis Kpis, IReadOnlyList<KitchenHomeDay> Daily,
    KitchenHomeSeason? Season, KitchenHomeMealCost? MealCost, KitchenHomeFund? Fund, IReadOnlyList<KitchenHomeInsight> Insights);

/// <summary>One figure and its comparison (B6): <see cref="Previous"/> is the same weekday last week for a "today" figure, the value
/// 7 days ago for a season figure; <see cref="ChangePercent"/> is null when <see cref="Previous"/> is 0 or unknown.</summary>
public sealed record KitchenHomeKpi(decimal Value, decimal? Previous, decimal? ChangePercent);

/// <summary><see cref="CostPerServing"/> is null without Kitchen.Costing.View.</summary>
public sealed record KitchenHomeKpis(
    KitchenHomeKpi PlannedToday, KitchenHomeKpi ProducedToday, KitchenHomeKpi DistributedToday, KitchenHomeKpi SeasonProduced,
    KitchenHomeKpi? CostPerServing, int ServingsOnHand, int BatchesExpiringIn24h);

/// <summary>One day of the 7-day chart: planned servings (lines planned that day, not cancelled), produced (finished that day),
/// distributed (servings that left batches that day).</summary>
public sealed record KitchenHomeDay(DateOnly Date, int Planned, int Produced, int Distributed);

/// <summary>The kitchen's Active season. <see cref="Pledged"/> = Σ sponsors' pledges, null without Kitchen.Costing.View.</summary>
public sealed record KitchenHomeSeason(
    Guid SeasonId, string NameAr, DateOnly StartDate, DateOnly EndDate, int Planned, int Produced, decimal? ProgressPercent,
    int DaysElapsed, int DaysTotal, decimal? TimePercent, decimal? Pledged);

/// <summary>The cost of one serving per week (8 weeks ending on the date): the batches produced that week, each at its stored materials
/// cost + its line's other costs (KMC). <see cref="Target"/> = the setting <c>Kitchen.MealCostTarget</c> (null = none).</summary>
public sealed record KitchenHomeMealCost(IReadOnlyList<KitchenHomeCostWeek> Weeks, decimal? Target);

public sealed record KitchenHomeCostWeek(DateOnly From, DateOnly To, int Servings, decimal? CostPerServing);

/// <summary>The fund that pays the kitchen (B9: the kitchen store's fund, else the Kitchen fund). <see cref="DaysOfCover"/> = balance ÷
/// the average daily spend of the last 14 days (null with no spend); <see cref="Low"/> when below <see cref="WarnDays"/>.
/// <see cref="Spend"/> splits the kitchen's spending from <see cref="SpendFrom"/> (the season's start, else 30 days back) to the date:
/// Materials, Labour, Gas, Other.</summary>
public sealed record KitchenHomeFund(
    Guid FundId, string NameAr, decimal Balance, decimal Pending, int PendingCount, decimal AverageDailySpend, decimal? DaysOfCover,
    int WarnDays, bool Low, DateOnly SpendFrom, IReadOnlyList<KitchenHomeSpendPart> Spend);

public sealed record KitchenHomeSpendPart(string Kind, string LabelAr, decimal Amount);

/// <summary>One sentence the home shows (at most 3, most severe first). Severity: <c>Danger</c> | <c>Warning</c> | <c>Info</c> |
/// <c>Good</c>. <see cref="Action"/> names the page the web opens (<c>lines</c>, <c>meals</c>, <c>fund</c>, <c>costs</c>), or null.</summary>
public sealed record KitchenHomeInsight(string Kind, string Severity, string TextAr, string? Action);

/// <summary>KH: <c>GET /api/kitchen/decisions?kitchenId</c> - what needs the caller's decision, each kind only to who can act on it.
/// At most 20 rows, most severe first; <see cref="Total"/> counts every row.</summary>
public sealed record GetKitchenDecisionsQuery(Guid? KitchenId) : IQuery<KitchenDecisions>;

public sealed record KitchenDecisions(int Total, IReadOnlyList<KitchenDecision> Items);

/// <summary>One question. <see cref="Key"/> changes when the facts change (the web hides a dismissed key until then).
/// <see cref="Actions"/> are codes the web turns into buttons: <c>distribute</c>, <c>waste</c>, <c>buy</c>, <c>openLine</c>,
/// <c>openPurchaseOrder</c>, <c>receive</c>, <c>openTransfer</c>, <c>approve</c>, <c>reject</c>, <c>openFund</c>, <c>finish</c>.</summary>
public sealed record KitchenDecision(
    string Kind, string Severity, string TitleAr, string DetailAr, string Key, Guid KitchenId, Guid? EntityId, string? EntityNumber,
    IReadOnlyList<string> Actions);
