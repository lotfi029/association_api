using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Planning;

/// <summary>
/// KS-A2 (P6): the availability of a set of required quantities in one kitchen on one date - the ONE
/// computation behind the availability endpoint, the production request's snapshot, the release's
/// purchase branch (P13) and request-materials (P14). In kitchen = non-expired <c>KitchenStock</c> (the
/// same definition <see cref="PlanShortageCalculator"/> uses); in transit = Pending deliveries; in the
/// kitchen's store and in the main inventory come from Inventory (<see cref="IKitchenStoreStockReader"/>).
/// </summary>
internal static class KitchenAvailability
{
    public const string Ready = "Ready";
    public const string RequestNeeded = "RequestNeeded";
    public const string PurchaseNeeded = "PurchaseNeeded";

    public static async Task<IReadOnlyList<IngredientAvailability>> ComputeAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
        Guid kitchenId, IReadOnlyDictionary<Guid, decimal> required, DateOnly date, CancellationToken ct)
    {
        Guid[] productIds = [.. required.Keys];
        if (productIds.Length == 0)
        {
            return [];
        }

        var inKitchen = (await db.KitchenStock.ApplyKitchenScope(kitchenContext)
                .Where(s => s.KitchenId == kitchenId && productIds.Contains(s.ProductId) && s.Quantity > 0)
                .Select(s => new { s.ProductId, s.Quantity, s.ExpiryDate })
                .ToListAsync(ct))
            .Where(s => s.ExpiryDate is null || s.ExpiryDate >= date)
            .GroupBy(s => s.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
        Dictionary<Guid, decimal> inTransit = await PlanShortageCalculator.InTransitAsync(db, kitchenContext, kitchenId, ct);
        Dictionary<Guid, decimal> reserved = await PlanShortageCalculator.ReservedByReadyAsync(db, kitchenContext, kitchenId, ct);
        var store = (await stores.GetAsync(kitchenId, productIds, date, ct)).ToDictionary(s => s.ProductId);
        var refs = (await products.GetAsync(productIds, ct)).ToDictionary(p => p.Id);

        return
        [
            .. productIds.Select(p =>
            {
                decimal need = required[p];
                decimal kitchen = inKitchen.GetValueOrDefault(p);
                decimal transit = inTransit.GetValueOrDefault(p);
                // SE-A2: kitchen stock counts net of what Ready orders already hold (R1's reservation).
                decimal held = reserved.GetValueOrDefault(p);
                decimal toRequest = Math.Max(0, need - Math.Max(0, kitchen - held) - transit);
                decimal inStore = store.TryGetValue(p, out KitchenStoreStockRef? s) ? s.InKitchenStores : 0;
                ProductRef? product = refs.GetValueOrDefault(p);
                return new IngredientAvailability(
                    p, product?.NameAr ?? string.Empty, product?.UnitNameAr, need, kitchen, transit, toRequest, inStore,
                    Math.Max(0, toRequest - inStore), s?.InMainInventory ?? 0, held);
            })
            .OrderBy(l => l.ProductNameAr, StringComparer.Ordinal),
        ];
    }

    public static string StatusOf(IReadOnlyList<IngredientAvailability> lines) =>
        lines.All(l => l.ToRequest == 0) ? Ready : lines.All(l => l.Missing == 0) ? RequestNeeded : PurchaseNeeded;
}
