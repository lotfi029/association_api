using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Masters;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2-K4 (plan §C.6 "Masters"): meal categories, meals + recipe versions, destinations, the kitchen ↔ store link.
/// Org-wide master data (no kitchen scope) except the store link (the kitchen's own).</summary>
internal sealed class MasterEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder kitchen = app.MapGroup("/api/kitchen").WithTags("Kitchen.Masters");

        // Meal categories (ME-2).
        kitchen.MapGet("/meal-categories", async (IQueryHandler<GetMealCategoriesQuery, IReadOnlyList<MealCategoryItem>> handler, CancellationToken ct, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetMealCategoriesQuery(includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.View);
        kitchen.MapPost("/meal-categories", async (CreateMealCategoryCommand command, ICommandHandler<CreateMealCategoryCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/meal-categories/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapPut("/meal-categories/{id:guid}", async (Guid id, UpdateMealCategoryRequest request, ICommandHandler<UpdateMealCategoryCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateMealCategoryCommand(id, request.NameAr), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapPut("/meal-categories/{id:guid}/active", async (Guid id, SetActiveRequest request, ICommandHandler<SetMealCategoryActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetMealCategoryActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);

        // Meals (ME-1…5).
        kitchen.MapGet("/meals", async (IQueryHandler<GetMealsQuery, IReadOnlyList<MealSummary>> handler, CancellationToken ct,
            string? search = null, Guid? categoryId = null, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetMealsQuery(search, categoryId, includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.View);
        kitchen.MapGet("/meals/{id:guid}", async (Guid id, IQueryHandler<GetMealQuery, MealDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMealQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.View);
        kitchen.MapPost("/meals", async (CreateMealCommand command, ICommandHandler<CreateMealCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/meals/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Create);
        kitchen.MapPut("/meals/{id:guid}", async (Guid id, UpdateMealRequest r, ICommandHandler<UpdateMealCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateMealCommand(id, r.NameAr, r.CategoryId, r.UnitLabel, r.ShelfLife, r.ShelfLifeUnit, r.Description), ct))
                .Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapPut("/meals/{id:guid}/active", async (Guid id, SetActiveRequest request, ICommandHandler<SetMealActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetMealActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.ChangeStatus);

        // Recipe versions (RC-1…5).
        kitchen.MapPost("/meals/{id:guid}/recipe-versions", async (Guid id, CreateRecipeVersionRequest r, ICommandHandler<CreateRecipeVersionCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CreateRecipeVersionCommand(id, r.NameAr, r.Mode, r.YieldServings, r.CopyFromVersionId), ct))
                .Match(vid => Results.Created($"/api/kitchen/recipe-versions/{vid}", new { id = vid }), p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapGet("/recipe-versions/{id:guid}", async (Guid id, IQueryHandler<GetRecipeVersionQuery, RecipeVersionDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetRecipeVersionQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.View);
        kitchen.MapPut("/recipe-versions/{id:guid}", async (Guid id, UpdateRecipeVersionRequest r, ICommandHandler<UpdateRecipeVersionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateRecipeVersionCommand(id, r.NameAr, r.Mode, r.YieldServings), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapPost("/recipe-versions/{id:guid}/ingredients", async (Guid id, AddRecipeIngredientRequest r, ICommandHandler<AddRecipeIngredientCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new AddRecipeIngredientCommand(id, r.ItemId, r.UomId, r.Qty, r.Notes), ct))
                .Match(iid => Results.Created($"/api/kitchen/recipe-versions/{id}", new { id = iid }), p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapPut("/recipe-versions/{id:guid}/ingredients/{ingredientId:guid}", async (Guid id, Guid ingredientId, UpdateRecipeIngredientRequest r, ICommandHandler<UpdateRecipeIngredientCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateRecipeIngredientCommand(id, ingredientId, r.UomId, r.Qty, r.Notes), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapDelete("/recipe-versions/{id:guid}/ingredients/{ingredientId:guid}", async (Guid id, Guid ingredientId, ICommandHandler<RemoveRecipeIngredientCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RemoveRecipeIngredientCommand(id, ingredientId), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapPost("/recipe-versions/{id:guid}/activate", async (Guid id, ICommandHandler<ActivateRecipeVersionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ActivateRecipeVersionCommand(id), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);
        kitchen.MapPost("/recipe-versions/{id:guid}/freeze", async (Guid id, ICommandHandler<FreezeRecipeVersionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new FreezeRecipeVersionCommand(id), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Meals.Update);

        // Destinations (MD-1, K6).
        kitchen.MapGet("/destinations", async (IQueryHandler<GetDestinationsQuery, IReadOnlyList<DestinationItem>> handler, CancellationToken ct,
            string? search = null, string? type = null, bool includeInactive = false) =>
            (await handler.HandleAsync(new GetDestinationsQuery(search, type, includeInactive), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Destinations.View);
        kitchen.MapPost("/destinations", async (CreateDestinationCommand command, ICommandHandler<CreateDestinationCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/destinations/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Destinations.Manage);
        kitchen.MapPut("/destinations/{id:guid}", async (Guid id, UpdateDestinationRequest r, ICommandHandler<UpdateDestinationCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateDestinationCommand(id, r.Type, r.NameAr, r.Address, r.Contact), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Destinations.Manage);
        kitchen.MapPut("/destinations/{id:guid}/active", async (Guid id, SetActiveRequest request, ICommandHandler<SetDestinationActiveCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetDestinationActiveCommand(id, request.IsActive), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Destinations.Manage);

        // The kitchen ↔ store link (KC-5).
        app.MapGet("/api/kitchens/{id:guid}/store", async (Guid id, IQueryHandler<GetKitchenStoreLinkQuery, KitchenStoreLink> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetKitchenStoreLinkQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .WithTags("Kitchen.Kitchens")
            .RequirePermission(KitchenPermissions.Kitchens.View);
    }
}
