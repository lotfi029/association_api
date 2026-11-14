using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Planning;

namespace Kitchen.Infrastructure.Planning;

/// <summary>
/// KV2-K5 (BRD §8, plan §C.3): the ONE definition of the planning quantities. Every read (the season overview, a meal plan,
/// an operational plan, reports, the close check) goes through these two functions - never re-spell a figure elsewhere.
/// Pure: the caller passes each plan's actual (Σ produced servings of its linked lines) and the meal's actual.
/// </summary>
internal static class PlanFigures
{
    /// <summary>§8.1.</summary>
    public static OperationalPlanFigures ForPlan(OperationalPlan plan, int actual)
    {
        int open = plan.IsOpen ? Math.Max(0, plan.PlannedQty - actual) : 0;
        int missed = plan.Status switch
        {
            OperationalPlanStatus.Closed or OperationalPlanStatus.Cancelled => plan.MissedQty ?? Math.Max(0, plan.PlannedQty - actual),
            _ => 0,
        };
        decimal execution = plan.PlannedQty == 0 ? 0 : decimal.Round(actual * 100m / plan.PlannedQty, 1);
        return new OperationalPlanFigures(plan.PlannedQty, actual, open, missed, Math.Max(0, actual - plan.PlannedQty), execution);
    }

    /// <summary>§8.2: the plans' totals plus the meal's whole production (linked or not).</summary>
    public static MealPlanFigures ForMealPlan(
        int? target, IReadOnlyList<(OperationalPlan Plan, OperationalPlanFigures Figures)> plans, int mealActual, int unplanned)
    {
        int planned = plans.Sum(p => p.Figures.Planned);
        int open = plans.Sum(p => p.Figures.Open);
        int missed = plans.Sum(p => p.Figures.Missed);
        int committed = mealActual + open;
        List<MissedByReason> byReason = [.. plans
            .Where(p => p.Figures.Missed > 0)
            .GroupBy(p => ReasonKey(p.Plan))
            .Select(g => new MissedByReason(g.Key, g.Sum(p => p.Figures.Missed)))
            .OrderByDescending(r => r.Missed).ThenBy(r => r.Reason, StringComparer.Ordinal)];
        return new MealPlanFigures(
            target,
            planned,
            mealActual,
            unplanned,
            open,
            missed,
            committed,
            target is { } t1 ? Math.Max(0, t1 - mealActual) : null,
            target is { } t2 ? Math.Max(0, t2 - committed) : null,
            target is { } t3 ? Math.Max(0, mealActual - t3) : 0,
            target is { } t4 && t4 > 0 ? decimal.Round(mealActual * 100m / t4, 1) : null,
            target is { } t5 && t5 < mealActual,
            byReason);
    }

    /// <summary>A Cancelled plan with no category reads "Cancelled"; a Closed one keeps its (system) reason.</summary>
    public static string ReasonKey(OperationalPlan plan) =>
        plan.MissedReason?.ToString() ?? (plan.Status == OperationalPlanStatus.Cancelled ? "Cancelled" : nameof(MissedReason.PeriodEnded));
}
