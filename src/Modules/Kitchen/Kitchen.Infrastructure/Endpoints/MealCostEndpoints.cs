using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>FIX-5 (<c>KITCHEN-MEAL-COST-PLAN.md</c> §3-§4): the cost of one meal in a batch (a production order), and the
/// manager's edit of the batch money. The only costing routes left - MC-A1/A2's price list, extras, standard costs,
/// dashboard and donation quotes were removed.</summary>
internal sealed class MealCostEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder orders = app.MapGroup("/api/production-orders").WithTags("Kitchen.Costing");

        orders.MapGet("/{id:guid}/meal-cost", async (Guid id, IQueryHandler<GetMealCostQuery, MealCost> handler, CancellationToken ct) =>
        {
            Result<MealCost> result = await handler.HandleAsync(new GetMealCostQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.View);

        orders.MapPut("/{id:guid}/batch-money", async (
            Guid id, SetBatchMoneyRequest request, ICommandHandler<SetBatchMoneyCommand, MealCost> handler, CancellationToken ct) =>
        {
            Result<MealCost> result = await handler.HandleAsync(new SetBatchMoneyCommand(id, request.Amount, request.Note), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.Manage);
    }

    private sealed record SetBatchMoneyRequest(decimal? Amount, string? Note);
}
