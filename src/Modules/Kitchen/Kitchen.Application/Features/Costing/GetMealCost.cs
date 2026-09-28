using BuildingBlocks.Messaging;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using SharedKernel;

namespace Kitchen.Application.Features.Costing;

/// <summary>Kitchen.Costing.View. FIX-5 (§4): the cost of one meal of a batch - <see cref="BatchMealCostCalculator"/>,
/// read through the kitchen scope (an order outside it is 404).</summary>
internal sealed class GetMealCostHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IIngredientValueSource values, IUnitCostEstimator estimator,
    IProductDirectory products, IEmployeeDirectory employees, TimeProvider timeProvider) : IQueryHandler<GetMealCostQuery, MealCost>
{
    public Task<Result<MealCost>> HandleAsync(GetMealCostQuery query, CancellationToken ct = default) =>
        new BatchMealCostCalculator(db, kitchenContext, values, estimator, products, employees, timeProvider).ComputeAsync(query.OrderId, ct);
}
