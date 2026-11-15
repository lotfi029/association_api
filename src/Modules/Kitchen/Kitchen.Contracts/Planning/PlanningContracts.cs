using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Planning;

// KV2-K5 (BRD §6, §7, §8): season planning - meal plans (the main plan per meal, D4), operational plans (D5/D7), the §8 figures
// (ONE calculator: PlanFigures), the season overview and the schedule.

/// <summary>§8.1 for one operational plan. Open counts only while Approved/InProgress; Missed is frozen when Closed/Cancelled
/// (0 when Completed). <see cref="ExecutionPercent"/> = actual ÷ planned × 100.</summary>
public sealed record OperationalPlanFigures(int Planned, int Actual, int Open, int Missed, int OverPlan, decimal ExecutionPercent);

/// <summary>§8.2 for a meal plan: the total of its operational plans PLUS unlinked production. Target may be null («—»).</summary>
public sealed record MealPlanFigures(
    int? Target, int PlannedTotal, int Actual, int Unplanned, int Open, int Missed, int Committed, int? RemainingTarget, int? RemainingUnplanned,
    int OverTarget, decimal? AchievementPercent, bool TargetBelowActual, IReadOnlyList<MissedByReason> MissedByReason);

public sealed record MissedByReason(string Reason, int Missed);

public sealed record PlanLineItem(
    Guid LineId, string Number, Guid RequestId, DateOnly PlannedDate, int PlannedServings, int ProducedServings, string Status, Guid? OperationalPlanId);

public sealed record OperationalPlanSummary(
    Guid Id, string Number, Guid KitchenId, Guid SeasonId, Guid MealPlanId, Guid MealId, string? MealNameAr, string NameAr, DateOnly FromDate,
    DateOnly ToDate, string? Description, string Status, DateOnly? EndedOn, string? MissedReason, string? MissedReasonText, string? CancelReason,
    OperationalPlanFigures Figures, int LineCount);

public sealed record OperationalPlanDetail(OperationalPlanSummary Plan, IReadOnlyList<PlanLineItem> Lines);

public sealed record MealPlanSummary(
    Guid Id, Guid KitchenId, Guid SeasonId, Guid MealId, string? MealNameAr, int? Target, bool IsAuto, string? Notes, MealPlanFigures Figures);

/// <summary>One meal plan expanded: its operational plans (each with its lines) and its unplanned lines.</summary>
public sealed record MealPlanRow(MealPlanSummary MealPlan, IReadOnlyList<OperationalPlanDetail> Plans, IReadOnlyList<PlanLineItem> UnplannedLines);

/// <summary>MP-6 / RP-1: the season planning overview - the season totals (sums of the meal plans) and one row per meal plan.</summary>
public sealed record SeasonPlanning(Guid SeasonId, string SeasonStatus, SeasonPlanTotals Totals, IReadOnlyList<MealPlanRow> MealPlans);

public sealed record SeasonPlanTotals(int? Target, int PlannedTotal, int Actual, int Unplanned, int Open, int Missed, int Committed);

public sealed record PlanHistoryItem(DateTime AtUtc, Guid? EmployeeId, string Action, string? FromStatus, string? ToStatus, int? OldTarget, int? NewTarget, string? Note);

public sealed record GetSeasonPlanningQuery(Guid SeasonId) : IQuery<SeasonPlanning>;

public sealed record GetMealPlanQuery(Guid Id) : IQuery<MealPlanRow>;

public sealed record GetMealPlanHistoryQuery(Guid Id) : IQuery<IReadOnlyList<PlanHistoryItem>>;

public sealed record CreateMealPlanCommand(Guid SeasonId, Guid MealId, int? Target, string? Notes) : ICommand<Guid>;

/// <summary>MP-3 (D3): any value, even below actual (a warning only); a reason is required.</summary>
public sealed record SetMealPlanTargetCommand(Guid Id, int? Target, string Reason) : ICommand;

public sealed record SetMealPlanTargetRequest(int? Target, string Reason);

public sealed record GetOperationalPlansQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, string? Status, DateOnly? From, DateOnly? To)
    : IQuery<IReadOnlyList<OperationalPlanSummary>>;

public sealed record GetOperationalPlanQuery(Guid Id) : IQuery<OperationalPlanDetail>;

public sealed record GetOperationalPlanHistoryQuery(Guid Id) : IQuery<IReadOnlyList<PlanHistoryItem>>;

/// <summary>OP-1: the meal plan is linked automatically, and created if missing (MP-2).</summary>
public sealed record CreateOperationalPlanCommand(
    Guid SeasonId, Guid MealId, string NameAr, int PlannedQty, DateOnly FromDate, DateOnly ToDate, string? Description) : ICommand<Guid>;

public sealed record UpdateOperationalPlanCommand(Guid Id, string NameAr, int PlannedQty, DateOnly FromDate, DateOnly ToDate, string? Description) : ICommand;

public sealed record UpdateOperationalPlanRequest(string NameAr, int PlannedQty, DateOnly FromDate, DateOnly ToDate, string? Description);

public sealed record ApproveOperationalPlanCommand(Guid Id) : ICommand;

public sealed record CancelOperationalPlanCommand(Guid Id, string Reason) : ICommand;

public sealed record ReasonRequest(string Reason);

/// <summary>§8.3: an optional reason category + text on a Closed or Cancelled plan.</summary>
public sealed record SetMissedReasonCommand(Guid Id, string Reason, string? Text) : ICommand;

public sealed record SetMissedReasonRequest(string Reason, string? Text);

public sealed record ScheduleItem(
    Guid LineId, string Number, Guid RequestId, string RequestNumber, DateOnly PlannedDate, Guid MealId, string? MealNameAr, int PlannedServings,
    int ProducedServings, string Status, Guid? OperationalPlanId, string? OperationalPlanNumber);

/// <summary>OP-10 / RP-11: production lines by date, across meals.</summary>
public sealed record GetScheduleQuery(Guid? KitchenId, Guid? SeasonId, DateOnly From, DateOnly To) : IQuery<IReadOnlyList<ScheduleItem>>;

/// <summary>D7 (Development only): run the plan-end evaluation as of a date (the daily job's own logic).</summary>
public sealed record RunPlanEndCommand(DateOnly AsOf) : ICommand<int>;
