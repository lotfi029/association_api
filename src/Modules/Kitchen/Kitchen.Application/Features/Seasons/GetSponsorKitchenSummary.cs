using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Seasons;

/// <summary>RD2 (P5): <c>GET /api/kitchen/sponsors/{supplierId}/summary</c>. Each part follows its own view permission;
/// orders and seasons go through <c>ApplyKitchenScope</c> (a KitchenManager sees their kitchens' only). Five reads at most.</summary>
internal sealed class GetSponsorKitchenSummaryHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser user)
    : IQueryHandler<GetSponsorKitchenSummaryQuery, SponsorKitchenSummary>
{
    public async Task<Result<SponsorKitchenSummary>> HandleAsync(GetSponsorKitchenSummaryQuery query, CancellationToken ct = default)
    {
        Guid id = query.SupplierId;
        List<SponsorMealItem>? meals = user.HasPermission(KitchenPermissions.Meals.View)
            ? await db.Meals.AsNoTracking().Where(m => m.SponsorSupplierId == id).OrderBy(m => m.NameAr).ThenBy(m => m.Id)
                .Select(m => new SponsorMealItem(m.Id, m.Code, m.NameAr, m.IsActive)).ToListAsync(ct)
            : null;

        List<SponsorOrderItem>? orders = null;
        if (user.HasPermission(KitchenPermissions.Production.View))
        {
            var rows = await db.ProductionOrders.AsNoTracking().ApplyKitchenScope(kitchenContext)
                .Where(o => o.SponsorSupplierId == id)
                .OrderByDescending(o => o.CreatedAtUtc).ThenBy(o => o.Id).Take(20)
                .Join(db.Kitchens, o => o.KitchenId, k => k.Id, (o, k) => new { o, KitchenNameAr = k.NameAr })
                .Join(db.Meals, x => x.o.MealId, m => m.Id, (x, m) => new { x.o, x.KitchenNameAr, MealNameAr = m.NameAr })
                .ToListAsync(ct);
            orders = [.. rows.Select(x => new SponsorOrderItem(
                x.o.Id, x.o.Number, x.o.KitchenId, x.KitchenNameAr, x.o.MealId, x.MealNameAr, x.o.Servings, x.o.Status.ToString(), x.o.ProductionDate))];
        }

        List<SponsorSeasonItem>? seasons = null;
        if (user.HasPermission(KitchenPermissions.Seasons.View))
        {
            var rows = await db.SeasonSponsors.AsNoTracking().Where(s => s.SupplierId == id)
                .Join(db.Seasons.AsNoTracking().ApplyKitchenScope(kitchenContext), s => s.SeasonId, z => z.Id, (s, z) => new { s, z })
                .Join(db.Kitchens, x => x.z.KitchenId, k => k.Id, (x, k) => new { x.s, x.z, KitchenNameAr = k.NameAr })
                .OrderByDescending(x => x.z.StartDate).ThenBy(x => x.s.Id)
                .ToListAsync(ct);
            seasons = [.. rows.Select(x => new SponsorSeasonItem(
                x.z.Id, x.z.Code, x.z.NameAr, x.z.KitchenId, x.KitchenNameAr, x.z.Status.ToString(), x.s.Role.ToString(),
                x.s.ContributionAr, x.s.PledgedAmount, x.s.IsActive))];
        }

        return Result.Success(new SponsorKitchenSummary(meals, orders, seasons));
    }
}
