using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Csv;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Kitchen.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

/// <summary>KV2-K5: shared rules of the planning writes.</summary>
/// <summary>KPW (2026-12-02): planning was removed - only the shared rules production still uses stay here.</summary>
internal static class PlanningRules
{
    public static Guid? Employee(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;

    public static async Task<Result<Meal>> ActiveMealAsync(KitchenDbContext db, Guid mealId, CancellationToken ct)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == mealId, ct);
        return meal is null ? MealErrors.NotFound : meal.IsActive ? meal : LineErrors.MealInactive;
    }
}

/// <summary>The season's §8 totals from its old meal plans' figures (the season report reads old planning data).</summary>
internal static class PlanTotals
{
    public static SeasonPlanTotals Of(IReadOnlyList<MealPlanFigures> f)
    {
        int? target = f.Count > 0 && f.All(x => x.Target is not null) ? f.Sum(x => x.Target!.Value) : f.Any(x => x.Target is not null) ? f.Sum(x => x.Target ?? 0) : null;
        return new SeasonPlanTotals(target, f.Sum(x => x.PlannedTotal), f.Sum(x => x.Actual), f.Sum(x => x.Unplanned), f.Sum(x => x.Open), f.Sum(x => x.Missed), f.Sum(x => x.Committed));
    }
}
