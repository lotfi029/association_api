using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KFIX-1/F2. Read-only - kitchen-scoped through <c>ApplyKitchenScope</c>/
/// <c>EnsureKitchenInScopeAsync</c>, gated on the existing <c>Kitchen.Stock.View</c> permission
/// (no new permission constant).</summary>
internal sealed class MealBatchEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder batches = app.MapGroup("/api/meal-batches").WithTags("Kitchen.MealBatches");

        batches.MapGet("/", async (
            IQueryHandler<GetMealBatchesQuery, MealBatchPage> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? mealId = null, bool onlyAvailable = true, int page = 0, int pageSize = 50) =>
        {
            Result<MealBatchPage> result = await handler.HandleAsync(new GetMealBatchesQuery(kitchenId, mealId, onlyAvailable, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Stock.View);

        batches.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetMealBatchQuery, MealBatchSummary> handler, CancellationToken ct) =>
        {
            Result<MealBatchSummary> result = await handler.HandleAsync(new GetMealBatchQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Stock.View);
    }
}
