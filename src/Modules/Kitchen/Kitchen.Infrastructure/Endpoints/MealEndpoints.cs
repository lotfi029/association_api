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

/// <summary>K3. Meal CRUD plus recipe-ingredient add/update/remove, all gated on
/// Kitchen.Meals.* - unscoped, matching the kitchen catalogue itself (K0 disagreement 6).</summary>
internal sealed class MealEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder meals = app.MapGroup("/api/meals").WithTags("Kitchen.Meals");

        meals.MapGet("/", async (
            IQueryHandler<GetMealsQuery, IReadOnlyList<MealSummary>> handler, CancellationToken ct, bool includeInactive = false, Guid? sponsorId = null) =>
        {
            Result<IReadOnlyList<MealSummary>> result = await handler.HandleAsync(new GetMealsQuery(includeInactive, sponsorId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.View);

        meals.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetMealQuery, MealDetail> handler, CancellationToken ct) =>
        {
            Result<MealDetail> result = await handler.HandleAsync(new GetMealQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.View);

        meals.MapPost("/", async (
            CreateMealCommand command, ICommandHandler<CreateMealCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/meals/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.Create);

        meals.MapPut("/{id:guid}", async (
            Guid id, UpdateMealRequest request, ICommandHandler<UpdateMealCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new UpdateMealCommand(id, request.NameAr, request.NameEn, request.YieldServings, request.ShelfLifeHours, request.SponsorSupplierId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.Update);

        meals.MapPut("/{id:guid}/active", async (
            Guid id, SetActiveRequest request, ICommandHandler<SetMealActiveCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetMealActiveCommand(id, request.IsActive), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.ChangeStatus);

        meals.MapPost("/{id:guid}/ingredients", async (
            Guid id, AddIngredientRequest request, ICommandHandler<AddRecipeIngredientCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(
                new AddRecipeIngredientCommand(id, request.ProductId, request.QuantityPerYield), ct);
            return result.Match(ingredientId => Results.Created($"/api/meals/{id}/ingredients/{ingredientId}", new { id = ingredientId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.Update);

        meals.MapPut("/ingredients/{ingredientId:guid}", async (
            Guid ingredientId, UpdateIngredientRequest request, ICommandHandler<UpdateRecipeIngredientCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateRecipeIngredientCommand(ingredientId, request.QuantityPerYield), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.Update);

        meals.MapDelete("/ingredients/{ingredientId:guid}", async (
            Guid ingredientId, ICommandHandler<RemoveRecipeIngredientCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveRecipeIngredientCommand(ingredientId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Meals.Update);
    }

    private sealed record UpdateMealRequest(string NameAr, string? NameEn, int YieldServings, int ShelfLifeHours, Guid? SponsorSupplierId = null);

    private sealed record SetActiveRequest(bool IsActive);

    private sealed record AddIngredientRequest(Guid ProductId, decimal QuantityPerYield);

    private sealed record UpdateIngredientRequest(decimal QuantityPerYield);
}
