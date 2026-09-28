using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class GetMealBatchesValidator : AbstractValidator<GetMealBatchesQuery>
{
    public GetMealBatchesValidator() => this.ApplyPagingRules(q => q.Page, q => q.PageSize);
}

/// <summary>Kitchen.Stock.View. KFIX-1/F2 - the first read of K7/K8's own <c>MealBatch</c>
/// ("meals on hand"); nothing before this session could list one. Kitchen-scoped through the
/// existing <c>ApplyKitchenScope(IQueryable&lt;MealBatch&gt;, ...)</c> overload (K1/K2), no new
/// AMS0002 pragma. Ordered by <c>UseByUtc</c> then <c>ProducedAtUtc</c> - the same order FEFO
/// uses. KFIX-1b added paging (<c>PagingRules</c>, no export flag on this query).</summary>
internal sealed class GetMealBatchesHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider, Suppliers.Contracts.ISupplierDirectory suppliers, ICurrentUser currentUser)
    : IQueryHandler<GetMealBatchesQuery, MealBatchPage>
{
    public async Task<Result<MealBatchPage>> HandleAsync(GetMealBatchesQuery query, CancellationToken ct = default)
    {
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        IQueryable<MealBatch> batches = db.MealBatches.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            batches = batches.Where(b => b.KitchenId == kitchenId);
        }

        if (query.MealId is { } mealId)
        {
            batches = batches.Where(b => b.MealId == mealId);
        }

        if (query.OnlyAvailable)
        {
            batches = batches.Where(b => b.RemainingQty > 0 && b.UseByUtc > now);
        }

        int totalCount = await batches.CountAsync(ct);

        List<MealBatchSummary> items = await batches
            .OrderBy(b => b.UseByUtc).ThenBy(b => b.ProducedAtUtc).ThenBy(b => b.Id)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(b => new MealBatchSummary(
                b.Id, b.KitchenId, b.MealId, b.ProductionOrderId, b.ProducedAtUtc, b.UseByUtc,
                b.ProducedQty, b.RemainingQty, b.UnitCost, b.IsPartiallyValued, b.UseByUtc <= now, b.SponsorSupplierId, null))
            .ToListAsync(ct);

        // KS-A2 (P2): the sponsor name, resolved server-side.
        Dictionary<Guid, string> sponsorNames = await Sponsors.NamesAsync(suppliers, items.Select(i => i.SponsorSupplierId), ct);
        bool money = currentUser.HasPermission(KitchenPermissions.Costing.View); // FIX-2 (D2)
        items = [.. items.Select(i => i with { SponsorNameAr = Sponsors.Name(sponsorNames, i.SponsorSupplierId), UnitCost = money ? i.UnitCost : null })];

        return Result.Success(new MealBatchPage(items, totalCount));
    }
}
