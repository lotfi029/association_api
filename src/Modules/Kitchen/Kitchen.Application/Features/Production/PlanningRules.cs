using BuildingBlocks;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>The shared rules production writes use (kept from the removed planning feature).</summary>
internal static class PlanningRules
{
    public static Guid? Employee(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;

    public static async Task<Result<Meal>> ActiveMealAsync(KitchenDbContext db, Guid mealId, CancellationToken ct)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == mealId, ct);
        return meal is null ? MealErrors.NotFound : meal.IsActive ? meal : LineErrors.MealInactive;
    }
}
