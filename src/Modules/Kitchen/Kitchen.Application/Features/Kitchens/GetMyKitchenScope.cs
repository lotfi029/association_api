using BuildingBlocks.Messaging;
using Kitchen.Contracts.Kitchens;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

/// <summary>
/// B1 (G3). KST (owner, 2026-12-03): there is no kitchen staff - every caller works in every ACTIVE kitchen, so this
/// answers them all with <c>HasAll</c> and <c>CanOperateAll</c> true. <see cref="ScopeItem.Code"/> is always <c>null</c>.
/// Bare <c>.RequireAuthorization()</c> - any authenticated caller, no specific permission.
/// </summary>
internal sealed class GetMyKitchenScopeHandler(KitchenDbContext db)
    : IQueryHandler<GetMyKitchenScopeQuery, MyKitchenScope>
{
    public async Task<Result<MyKitchenScope>> HandleAsync(GetMyKitchenScopeQuery query, CancellationToken ct = default)
    {
        List<ScopeItem> items = await db.Kitchens
            .Where(k => k.IsActive)
            .OrderBy(k => k.NameAr).ThenBy(k => k.Id)
            .Select(k => new ScopeItem(k.Id, null, k.NameAr, k.IsActive, true))
            .ToListAsync(ct);

        return Result.Success(new MyKitchenScope(true, true, items));
    }
}
