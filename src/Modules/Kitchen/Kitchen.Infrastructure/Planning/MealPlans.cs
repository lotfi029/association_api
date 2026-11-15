using Kitchen.Domain.Planning;
using Kitchen.Domain.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Infrastructure.Planning;

/// <summary>KV2-K5 (BRD MP-2, D4): the meal plan of a meal in a season - created automatically, with no target, the first time
/// an operational plan or a production line needs it. One place, so the auto-create and its history row never diverge.</summary>
internal static class MealPlans
{
    public const string ActionAdded = "Added";
    public const string ActionAutoAdded = "AutoAdded";

#pragma warning disable AMS0002 // stages an Add only (no read); the caller passed the season's kitchen scope check
    /// <summary>Stages a new meal plan and its history row (no save).</summary>
    public static Result<SeasonMealPlan> New(KitchenDbContext db, Season season, Guid mealId, int? target, bool isAuto, string? notes, Guid? employeeId, DateTime nowUtc)
    {
        Result<SeasonMealPlan> created = SeasonMealPlan.Create(season.KitchenId, season.Id, mealId, target, isAuto, notes);
        if (created.IsFailure)
        {
            return created;
        }

        db.SeasonMealPlans.Add(created.Value!);
        db.SeasonMealPlanHistory.Add(SeasonMealPlanHistory.Record(
            created.Value!.Id, isAuto ? ActionAutoAdded : ActionAdded, null, target, null, employeeId, nowUtc));
        return created;
    }
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // the caller already passed the season's kitchen scope check; this reads that season's meal plan only
    /// <summary>The season's meal plan of the meal, auto-created when missing (no save; a concurrent duplicate is the unique
    /// index's 409).</summary>
    public static async Task<Result<SeasonMealPlan>> EnsureAsync(KitchenDbContext db, Season season, Guid mealId, Guid? employeeId, DateTime nowUtc, CancellationToken ct)
    {
        SeasonMealPlan? existing = db.SeasonMealPlans.Local.FirstOrDefault(m => m.SeasonId == season.Id && m.MealId == mealId)
            ?? await db.SeasonMealPlans.FirstOrDefaultAsync(m => m.SeasonId == season.Id && m.MealId == mealId, ct);
        return existing is not null ? existing : New(db, season, mealId, null, isAuto: true, null, employeeId, nowUtc);
    }
#pragma warning restore AMS0002
}
