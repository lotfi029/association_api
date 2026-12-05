using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Masters;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KL-A2: the add-line preview. Needed = the recipe version's requirement for the servings (the approval's scaling rule,
/// <see cref="RecipeVersion.Requirement"/>); in the kitchen store and in the chosen warehouse are today's balances (shared
/// stock, no reservation - Q10); the price order is the approval's (<see cref="LineMaterialsPlanner.PricesAsync"/>).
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
        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        Guid storeId = store?.WarehouseId ?? Guid.Empty;

        Dictionary<Guid, decimal> inStore = itemIds.Count == 0 || store is null
            ? []
            : (await stock.GetStoreBalancesAsync(storeId, itemIds, ct)).GroupBy(b => b.ItemId).ToDictionary(g => g.Key, g => g.Sum(b => b.Qty));
        Dictionary<Guid, decimal> inWarehouse = itemIds.Count == 0 || query.WarehouseId is not { } warehouseId || warehouseId == storeId
            ? []
            : (await stock.GetWarehouseBalancesAsync(itemIds, ct)).Where(b => b.WarehouseId == warehouseId)
                .GroupBy(b => b.ItemId).ToDictionary(g => g.Key, g => g.Sum(b => b.Qty));
        Dictionary<Guid, KitchenItemRef> refs = itemIds.Count == 0 ? [] : (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(r => r.ItemId);
        Dictionary<Guid, (decimal? Price, string Source)> prices = itemIds.Count == 0
            ? []
            : await LineMaterialsPlanner.PricesAsync(stock, estimator, storeId, itemIds, ct);

        bool money = CostVisibility.Visible(currentUser);
        decimal? total = null;
        List<ProductionLinePreviewItem> items = [];
        foreach (IGrouping<Guid, RecipeVersionIngredient> item in rows.GroupBy(r => r.ItemId))
        {
            decimal needed = decimal.Round(version.Requirement(item.Sum(r => r.StockQty), query.Servings), 3);
            decimal s = inStore.GetValueOrDefault(item.Key);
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
