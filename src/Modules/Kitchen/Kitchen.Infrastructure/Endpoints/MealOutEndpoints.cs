using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.MealsOut;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2-K8 (plan §C.6 "Meals out"): meal batches, meal distributions (approve, dispatch, deliver, cancel) and meal waste.
/// Gates: Stock.View reads batches; MealDistributions.View/Create/Confirm (approve, dispatch, deliver)/Cancel; MealWaste.View/Create.</summary>
internal sealed class MealOutEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder k = app.MapGroup("/api/kitchen").WithTags("Kitchen.MealsOut");

        k.MapGet("/meal-batches", async (IQueryHandler<GetMealBatchesQuery, IReadOnlyList<MealBatchSummary>> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? mealId = null, Guid? lineId = null, string? status = null, int? expiringWithinHours = null) =>
            (await handler.HandleAsync(new GetMealBatchesQuery(kitchenId, mealId, lineId, status, expiringWithinHours), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Stock.View);
        k.MapGet("/meal-batches/{id:guid}", async (Guid id, IQueryHandler<GetMealBatchQuery, MealBatchSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMealBatchQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Stock.View);

        k.MapGet("/meal-distributions", async (IQueryHandler<GetMealDistributionsQuery, IReadOnlyList<MealDistributionSummary>> handler, CancellationToken ct,
            Guid? kitchenId = null, string? status = null, string? mode = null) =>
            (await handler.HandleAsync(new GetMealDistributionsQuery(kitchenId, status, mode), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.View);
        k.MapGet("/meal-distributions/{id:guid}", async (Guid id, IQueryHandler<GetMealDistributionQuery, MealDistributionSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMealDistributionQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.View);
        k.MapPost("/meal-distributions", async (CreateMealDistributionCommand command, ICommandHandler<CreateMealDistributionCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/meal-distributions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Create);
        k.MapPost("/meal-distributions/{id:guid}/approve", async (Guid id, ICommandHandler<ApproveMealDistributionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveMealDistributionCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Confirm);
        k.MapPost("/meal-distributions/{id:guid}/dispatch", async (Guid id, ICommandHandler<DispatchMealDistributionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new DispatchMealDistributionCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Confirm);
        k.MapPost("/meal-distributions/{id:guid}/deliver", async (Guid id, DeliverRequest r, ICommandHandler<DeliverMealDistributionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new DeliverMealDistributionCommand(id, r.ActualDate, r.ReceiverName, r.Lines, r.ShortfallReason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Confirm);
        k.MapPost("/meal-distributions/{id:guid}/cancel", async (Guid id, MealDistributionReason r, ICommandHandler<CancelMealDistributionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelMealDistributionCommand(id, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Cancel);

        k.MapGet("/meal-waste", async (IQueryHandler<GetMealWasteQuery, IReadOnlyList<MealWasteSummary>> handler, CancellationToken ct, Guid? kitchenId = null, Guid? mealBatchId = null) =>
            (await handler.HandleAsync(new GetMealWasteQuery(kitchenId, mealBatchId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealWaste.View);
        k.MapPost("/meal-waste", async (CreateMealWasteCommand command, ICommandHandler<CreateMealWasteCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/meal-waste/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealWaste.Create);
    }
}
