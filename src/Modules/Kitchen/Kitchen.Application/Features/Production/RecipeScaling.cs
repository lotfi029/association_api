using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Masters;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// MCS (owner 2026-12-09): the ONE place a recipe version becomes a line's item totals for a number of meals. Each item =
/// Σ its stock quantities ÷ batch size × meals (<see cref="RecipeVersion.Requirement"/>, never whole batches), rounded to
/// 3 decimals; an item whose stock unit takes no fractions is rounded UP to the next whole unit (32.5 eggs → 33), because the
/// stock engine refuses a fraction there. The add-line preview, a Draft line's materials and approval all call it.
/// </summary>
internal static class RecipeScaling
{
    public static async Task<Dictionary<Guid, decimal>> TotalsAsync(
        IKitchenStockPosting stock, RecipeVersion version, IReadOnlyCollection<RecipeVersionIngredient> rows, int servings, CancellationToken ct)
    {
        List<Guid> itemIds = [.. rows.Select(r => r.ItemId).Distinct()];
        HashSet<Guid> whole = itemIds.Count == 0
            ? []
            : [.. (await stock.GetItemsAsync(itemIds, ct)).Where(i => !i.AllowsFractions).Select(i => i.ItemId)];
        return rows.GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => Total(version, g.Sum(r => r.StockQty), servings, whole.Contains(g.Key)));
    }

    public static decimal Total(RecipeVersion version, decimal stockQty, int servings, bool wholeUnits)
    {
        decimal exact = version.Requirement(stockQty, servings);
        decimal total = decimal.Round(exact, 3);
        if (wholeUnits)
        {
            return decimal.Ceiling(total);
        }

        // A pinch (0.0004 of salt for one meal) never rounds away to nothing: the smallest stock quantity is 0.001.
        return total == 0 && exact > 0 ? 0.001m : total;
    }
}
