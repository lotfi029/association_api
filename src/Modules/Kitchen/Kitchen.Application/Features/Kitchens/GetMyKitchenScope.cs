using BuildingBlocks.Messaging;
using Kitchen.Contracts;
using Kitchen.Contracts.Kitchens;
using Kitchen.Domain.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

/// <summary>
/// B1 (G3), mirroring <c>Inventory.Application.Features.Warehouses.GetMyWarehouseScopeHandler</c>
/// exactly. One database read: when <see cref="IKitchenContext.HasAllKitchens"/> is true, every
/// ACTIVE kitchen; otherwise only the kitchens the caller is staff of
/// (<see cref="IKitchenContext.StaffedKitchenIds"/>), active OR inactive. <c>KitchenSite</c> is not
/// one of AMS0002's own watched types, so this needs no suppression pragma. <see cref="ScopeItem.Code"/>
/// is always <c>null</c> - <see cref="KitchenSummary"/> has no code field. Bare
/// <c>.RequireAuthorization()</c> - any authenticated caller, no specific permission.
/// </summary>
internal sealed class GetMyKitchenScopeHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMyKitchenScopeQuery, MyKitchenScope>
{
    public async Task<Result<MyKitchenScope>> HandleAsync(GetMyKitchenScopeQuery query, CancellationToken ct = default)
    {
        IQueryable<KitchenSite> kitchens = kitchenContext.HasAllKitchens
            ? db.Kitchens.Where(k => k.IsActive)
            : db.Kitchens.Where(k => kitchenContext.StaffedKitchenIds.Contains(k.Id));

        List<ScopeItem> items = await kitchens
            .OrderBy(k => k.NameAr).ThenBy(k => k.Id)
            .Select(k => new ScopeItem(
                k.Id, null, k.NameAr, k.IsActive,
                kitchenContext.CanOperateAllKitchens || kitchenContext.StaffedKitchenIds.Contains(k.Id)))
            .ToListAsync(ct);

        return Result.Success(new MyKitchenScope(
            kitchenContext.HasAllKitchens, kitchenContext.CanOperateAllKitchens, items));
    }
}
