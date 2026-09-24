using BuildingBlocks.Messaging;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

/// <summary>Kitchen.Stock.View. KFIX-1/F2 - the first read of K7/K8's own <c>MealBatch</c>
/// ("meals on hand"); nothing before this session could list one. Kitchen-scoped through the
/// existing <c>ApplyKitchenScope(IQueryable&lt;MealBatch&gt;, ...)</c> overload (K1/K2), no new
/// AMS0002 pragma. Ordered by <c>UseByUtc</c> then <c>ProducedAtUtc</c> - the same order FEFO
/// uses.</summary>
internal sealed class GetMealBatchesHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : IQueryHandler<GetMealBatchesQuery, IReadOnlyList<MealBatchSummary>>
{
    public async Task<Result<IReadOnlyList<MealBatchSummary>>> HandleAsync(GetMealBatchesQuery query, CancellationToken ct = default)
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

        List<MealBatchSummary> items = await batches
            .OrderBy(b => b.UseByUtc).ThenBy(b => b.ProducedAtUtc).ThenBy(b => b.Id)
            .Select(b => new MealBatchSummary(
                b.Id, b.KitchenId, b.MealId, b.ProductionOrderId, b.ProducedAtUtc, b.UseByUtc,
                b.ProducedQty, b.RemainingQty, b.UnitCost, b.IsPartiallyValued, b.UseByUtc <= now))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<MealBatchSummary>>(items);
    }
}
