using Kitchen.Domain.Meals;

namespace Kitchen.Application.Features.Planning;

/// <summary>KS-A2 (P6): D-KIT-14's scaling rule in one place - a recipe is written per
/// <c>YieldServings</c> batch, and N servings cook <c>ceil(N ÷ YieldServings)</c> whole batches. Used by
/// <see cref="PlanOrderFactory"/> (order lines), <see cref="PlanShortageCalculator"/> (plan requirements)
/// and the meal availability check, so the three never disagree.</summary>
internal static class RecipeRequirement
{
    public static decimal Batches(int servings, int yieldServings) => Math.Ceiling((decimal)servings / yieldServings);

    /// <summary>Required quantity per ingredient product for <paramref name="servings"/> of the meal.</summary>
    public static Dictionary<Guid, decimal> For(Meal meal, IEnumerable<RecipeIngredient> ingredients, int servings)
    {
        decimal batches = Batches(servings, meal.YieldServings);
        Dictionary<Guid, decimal> required = [];
        foreach (RecipeIngredient ingredient in ingredients.Where(i => i.MealId == meal.Id))
        {
            decimal need = batches * ingredient.QuantityPerYield;
            required[ingredient.ProductId] = required.TryGetValue(ingredient.ProductId, out decimal existing) ? existing + need : need;
        }

        return required;
    }
}
