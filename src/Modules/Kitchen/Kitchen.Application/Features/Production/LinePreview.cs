using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Masters;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KL-A2: the add-line preview. Needed = the recipe version's requirement for the servings (the approval's scaling rule,
/// <see cref="RecipeVersion.Requirement"/>); in the line's warehouse is its shared stock today
/// (no reservation - Q10); the price order is the approval's (<see cref="LineMaterialsPlanner.PricesAsync"/>).
/// Nothing is written.
/// </summary>
internal sealed class GetProductionLinePreviewHandler(
    KitchenDbContext db, IKitchenStockPosting stock, IUnitCostEstimator estimator, ICurrentUser currentUser)
    : IQueryHandler<GetProductionLinePreviewQuery, ProductionLinePreview>
{
    public async Task<Result<ProductionLinePreview>> HandleAsync(GetProductionLinePreviewQuery query, CancellationToken ct = default)
    {
        if (query.Servings is <= 0 or > ProductionRules.MaxServings)
        {
            return Error.BadRequest("Domain.ValueOutOfRange", "Servings out of range.");
        }

        Result<Guid> recipe = await ProductionRules.RecipeAsync(db, query.MealId, query.RecipeVersionId, ct);
        if (recipe.IsFailure)
        {
            return recipe.Error;
        }

        RecipeVersion? version = await db.RecipeVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == recipe.Value, ct);
        if (version is null)
        {
            return RecipeErrors.NotFound;
        }

        List<RecipeVersionIngredient> rows = await db.RecipeVersionIngredients.AsNoTracking().Where(i => i.VersionId == version.Id).ToListAsync(ct);
        List<Guid> itemIds = [.. rows.Select(r => r.ItemId).Distinct()];
        // KL-A6: the line's warehouse is the chosen one, else the default kitchen warehouse; what it offers is its shared stock
        // (balance − what other lines retain there - Q10, no reservation). There is no kitchen store any more (InStore = 0).
        Guid? warehouseId = query.WarehouseId ?? await KitchenWarehouseList.DefaultAsync(db, ct);
        Dictionary<Guid, decimal> inWarehouse = itemIds.Count == 0 || warehouseId is not { } wh
            ? []
            : await LineMaterials.SharedAsync(db, stock, wh, ct);
        Dictionary<Guid, KitchenItemRef> refs = itemIds.Count == 0 ? [] : (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(r => r.ItemId);
        Dictionary<Guid, (decimal? Price, string Source)> prices = itemIds.Count == 0
            ? []
            : await LineMaterialsPlanner.PricesAsync(stock, estimator, warehouseId ?? Guid.Empty, itemIds, ct);

        Dictionary<Guid, decimal> totals = await RecipeScaling.TotalsAsync(stock, version, rows, query.Servings, ct);
        bool money = CostVisibility.Visible(currentUser);
        decimal? total = null;
        List<ProductionLinePreviewItem> items = [];
        foreach (IGrouping<Guid, RecipeVersionIngredient> item in rows.GroupBy(r => r.ItemId))
        {
            decimal needed = totals[item.Key];
            decimal s = 0;
            decimal w = inWarehouse.GetValueOrDefault(item.Key);
            (decimal? price, string source) = prices.GetValueOrDefault(item.Key, (null, "None"));
            decimal? value = price is { } p ? decimal.Round(needed * p, 2) : null;
            if (value is { } v)
            {
                total = (total ?? 0) + v;
            }

            refs.TryGetValue(item.Key, out KitchenItemRef? itemRef);
            items.Add(new ProductionLinePreviewItem(
                item.Key, itemRef?.NameAr, itemRef?.StockUomNameAr, needed, s, w, s + w >= needed,
                money ? price : null, source, money ? value : null));
        }

        items.Sort((a, b) => string.CompareOrdinal(a.ItemNameAr, b.ItemNameAr));
        return new ProductionLinePreview(
            version.Id, query.Servings, items, items.All(i => i.Enough),
            money ? total : null, money && total is { } t ? decimal.Round(t / query.Servings, 2) : null);
    }
}
