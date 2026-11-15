using BuildingBlocks.Messaging;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Masters;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Masters;

/// <summary>KV2-K4 (KC-5): the kitchen ↔ store link, read from Inventory (the one store warehouse with this KitchenId). Gated on
/// Kitchens.View; a kitchen the caller doesn't see is 404.</summary>
internal sealed class GetKitchenStoreLinkHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock)
    : IQueryHandler<GetKitchenStoreLinkQuery, KitchenStoreLink>
{
    public async Task<Result<KitchenStoreLink>> HandleAsync(GetKitchenStoreLinkQuery query, CancellationToken ct = default)
    {
        bool visible = kitchenContext.HasAllKitchens || kitchenContext.StaffedKitchenIds.Contains(query.KitchenId);
        if (!visible || !await db.Kitchens.AnyAsync(k => k.Id == query.KitchenId, ct))
        {
            return KitchenErrors.NotFound;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(query.KitchenId, ct);
        return new KitchenStoreLink(query.KitchenId, store?.WarehouseId, store?.Code, store?.NameAr, store?.IsActive, store?.RequireReceiving);
    }
}
