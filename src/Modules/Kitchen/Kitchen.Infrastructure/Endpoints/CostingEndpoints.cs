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

/// <summary>MC-A1 (§3.3): the price list, meal extras, the standard-cost calculator and list, standard snapshots, and
/// order extras. View reads, Manage writes; the Cook holds neither.</summary>
internal sealed class CostingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder kitchen = app.MapGroup("/api/kitchen").WithTags("Kitchen.Costing");

        kitchen.MapGet("/ingredient-prices", async (
            IQueryHandler<GetIngredientPricesQuery, IReadOnlyList<ProductPriceSummary>> handler, CancellationToken ct,
            Guid? productId = null, bool unpricedOnly = false) =>
        {
            Result<IReadOnlyList<ProductPriceSummary>> result = await handler.HandleAsync(new GetIngredientPricesQuery(productId, unpricedOnly), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.View);

        kitchen.MapPost("/ingredient-prices", async (
            AddIngredientPriceCommand command, ICommandHandler<AddIngredientPriceCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/kitchen/ingredient-prices/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.Manage);

        kitchen.MapPut("/ingredient-prices/{id:guid}", async (
            Guid id, UpdatePriceRequest request, ICommandHandler<UpdateIngredientPriceCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateIngredientPriceCommand(id, request.UnitPrice, request.EffectiveFrom, request.Notes, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.Manage);

        kitchen.MapGet("/meals/{id:guid}/cost-extras", async (
            Guid id, IQueryHandler<GetMealCostExtrasQuery, IReadOnlyList<MealCostExtraItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<MealCostExtraItem>> result = await handler.HandleAsync(new GetMealCostExtrasQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.View);

        kitchen.MapPost("/meals/{id:guid}/cost-extras", async (
            Guid id, ExtraRequest request, ICommandHandler<AddMealCostExtraCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddMealCostExtraCommand(id, request.NameAr, request.Basis, request.Amount), ct);
            return result.Match(extraId => Results.Created($"/api/kitchen/meals/{id}/cost-extras", new { id = extraId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.Manage);

        kitchen.MapPut("/meals/cost-extras/{extraId:guid}", async (
            Guid extraId, ExtraRequest request, ICommandHandler<UpdateMealCostExtraCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateMealCostExtraCommand(extraId, request.NameAr, request.Basis, request.Amount), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.Manage);

        // DELETE deactivates (BR-007) - the extra stays in the history.
        kitchen.MapDelete("/meals/cost-extras/{extraId:guid}", async (
            Guid extraId, ICommandHandler<DeactivateMealCostExtraCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DeactivateMealCostExtraCommand(extraId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.Manage);

        kitchen.MapGet("/meals/{id:guid}/standard-cost", async (
            Guid id, IQueryHandler<GetMealStandardCostQuery, MealStandardCostResult> handler, CancellationToken ct,
            int servings = 1, DateOnly? date = null) =>
        {
            Result<MealStandardCostResult> result = await handler.HandleAsync(new GetMealStandardCostQuery(id, servings, date), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.View);

        kitchen.MapGet("/meals/{id:guid}/standard-costs", async (
            Guid id, IQueryHandler<GetMealStandardCostHistoryQuery, IReadOnlyList<MealStandardCostSnapshotItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<MealStandardCostSnapshotItem>> result = await handler.HandleAsync(new GetMealStandardCostHistoryQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.View);

        kitchen.MapGet("/costing/meals", async (
            IQueryHandler<GetMealCostingQuery, IReadOnlyList<MealCostingRow>> handler, CancellationToken ct, bool includeInactive = false) =>
        {
            Result<IReadOnlyList<MealCostingRow>> result = await handler.HandleAsync(new GetMealCostingQuery(includeInactive), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.View);

        // M4: the extras actually spent on an order.
        RouteGroupBuilder orders = app.MapGroup("/api/production-orders").WithTags("Kitchen.Costing");

        orders.MapGet("/{id:guid}/extras", async (
            Guid id, IQueryHandler<GetProductionOrderExtrasQuery, IReadOnlyList<ProductionOrderExtraItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<ProductionOrderExtraItem>> result = await handler.HandleAsync(new GetProductionOrderExtrasQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.View);

        orders.MapPost("/{id:guid}/extras", async (
            Guid id, OrderExtraRequest request, ICommandHandler<AddProductionOrderExtraCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddProductionOrderExtraCommand(id, request.NameAr, request.Amount), ct);
            return result.Match(extraId => Results.Created($"/api/production-orders/{id}/extras", new { id = extraId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.Manage);

        orders.MapPut("/extras/{extraId:guid}", async (
            Guid extraId, OrderExtraRequest request, ICommandHandler<UpdateProductionOrderExtraCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateProductionOrderExtraCommand(extraId, request.NameAr, request.Amount), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Costing.Manage);
    }

    private sealed record UpdatePriceRequest(decimal? UnitPrice, DateOnly? EffectiveFrom, string? Notes, bool IsActive = true);

    private sealed record ExtraRequest(string NameAr, string Basis, decimal Amount);

    private sealed record OrderExtraRequest(string NameAr, decimal Amount);
}
