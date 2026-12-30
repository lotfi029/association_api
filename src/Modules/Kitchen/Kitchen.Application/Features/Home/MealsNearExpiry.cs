using Kitchen.Domain.Meals;

namespace Kitchen.Application.Features.Home;

/// <summary>The meal batches with servings left that end within the hours of the setting (<see cref="KitchenNumbers"/>): one rule for the
/// kitchen's home, its reports and the notification (association_docs#301).</summary>
internal static class MealsNearExpiry
{
    public static IQueryable<MealBatch> WhereNearExpiry(this IQueryable<MealBatch> batches, DateTime now, KitchenNumbers numbers)
    {
        DateTime until = now.AddHours(numbers.MealsExpiringHours);
        return batches.Where(b => b.RemainingQty > 0 && b.UseByUtc > now && b.UseByUtc <= until);
    }

    public static bool IsNear(DateTime useByUtc, DateTime now, KitchenNumbers numbers) =>
        useByUtc > now && useByUtc <= now.AddHours(numbers.MealsExpiringHours);
}
