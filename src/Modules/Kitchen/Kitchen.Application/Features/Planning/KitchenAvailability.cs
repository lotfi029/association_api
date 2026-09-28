using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Planning;

/// <summary>
/// KS-A2 (P6): the availability of a set of required quantities in one kitchen on one date - the ONE
/// computation behind the availability endpoint, the production request's snapshot, the release's
/// purchase branch (P13) and request-materials (P14). In kitchen / reserved come from <see cref="KitchenFreeStock"/> (FIX-1
/// A4, the one rule); in transit = Pending deliveries; in the kitchen's store and in the main
/// inventory come from Inventory (<see cref="IKitchenStoreStockReader"/>). Kitchen and store stock use ONE expiry date (FIX-4 M2):
/// <c>date</c> or today, whichever is later.
/// </summary>
internal static class KitchenAvailability
{
    public const string Ready = "Ready";
    public const string RequestNeeded = "RequestNeeded";
    public const string PurchaseNeeded = "PurchaseNeeded";

    public static async Task<IReadOnlyList<IngredientAvailability>> ComputeAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
        Guid kitchenId, IReadOnlyDictionary<Guid, decimal> required, DateOnly date, DateOnly today, CancellationToken ct)
    {
        Guid[] productIds = [.. required.Keys];
        if (productIds.Length == 0)
        {
            return [];
        }

        // FIX-4 (M2): one date for kitchen and store stock - the requested date, or today if that is later.
        DateOnly asOf = KitchenFreeStock.AsOfFor(today, date);
        KitchenFreeStockSnapshot free = await KitchenFreeStock.ReadAsync(db, kitchenId, [], asOf, ct);
        Dictionary<Guid, decimal> inTransit = await PlanShortageCalculator.InTransitAsync(db, kitchenContext, kitchenId, ct);
        var store = (await stores.GetAsync(kitchenId, productIds, asOf, ct)).ToDictionary(s => s.ProductId);
        var refs = (await products.GetAsync(productIds, ct)).ToDictionary(p => p.Id);

        return
        [
            .. productIds.Select(p =>
            {
                decimal need = required[p];
                decimal kitchen = free.Stock.GetValueOrDefault(p);
                decimal transit = inTransit.GetValueOrDefault(p);
                // SE-A2: kitchen stock counts net of what Ready orders already hold (R1's reservation).
                decimal held = free.Reserved.GetValueOrDefault(p);
                decimal toRequest = Math.Max(0, need - free.Free(p) - transit);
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
