using BuildingBlocks.Messaging;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

/// <summary>Kitchen.Meals.View. Unscoped by design - the meal/recipe catalogue is master data
/// shared across every kitchen (K0 disagreement 6's own reasoning applied to a second unscoped
/// catalogue).</summary>
internal sealed class GetMealsHandler(KitchenDbContext db, Suppliers.Contracts.ISupplierDirectory suppliers) : IQueryHandler<GetMealsQuery, IReadOnlyList<MealSummary>>
{
    public async Task<Result<IReadOnlyList<MealSummary>>> HandleAsync(GetMealsQuery query, CancellationToken ct = default)
    {
        IQueryable<Meal> meals = db.Meals;
        if (!query.IncludeInactive)
        {
            meals = meals.Where(m => m.IsActive);
        }

        // KS-A2 (P1): ?sponsorId= narrows to one sponsor's meals; the sponsor's name is resolved here.
        if (query.SponsorId is { } sponsorId)
        {
            meals = meals.Where(m => m.SponsorSupplierId == sponsorId);
        }

        List<MealSummary> summaries = await meals
            .OrderBy(m => m.Code).ThenBy(m => m.Id)
            .Select(m => new MealSummary(m.Id, m.Code, m.NameAr, m.NameEn, m.YieldServings, m.ShelfLifeHours, m.IsActive, m.SponsorSupplierId, null))
            .ToListAsync(ct);

        Dictionary<Guid, string> names = await Sponsors.NamesAsync(suppliers, summaries.Select(s => s.SponsorSupplierId), ct);
        return Result.Success<IReadOnlyList<MealSummary>>([.. summaries.Select(s => s with { SponsorNameAr = Sponsors.Name(names, s.SponsorSupplierId) })]);
    }
}
