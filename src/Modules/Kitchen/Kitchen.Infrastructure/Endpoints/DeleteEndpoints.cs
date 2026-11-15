using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Deletion;
using Kitchen.Infrastructure.Deletion;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2-K9 (plan §C.4, BRD §19): <c>GET …/{id}/delete-preview</c> and <c>DELETE …/{id}</c> (body <c>{ reason, cascade,
/// token }</c>) on every deletable kitchen resource, each gated by its group's delete permission (19.4); plus the deletion log.</summary>
internal sealed class DeleteEndpoints : IEndpoint
{
    /// <summary>(route under /api/kitchen or /api for the kitchens themselves, planner entity, delete permission).</summary>
    internal static readonly (string Route, string Entity, string Permission)[] Resources =
    [
        ("/api/kitchen/production-runs", KitchenDeletePlanner.Run, KitchenPermissions.Delete.Production),
        ("/api/kitchen/production-lines", KitchenDeletePlanner.Line, KitchenPermissions.Delete.Production),
        ("/api/kitchen/production-requests", KitchenDeletePlanner.Request, KitchenPermissions.Delete.Requests),
        ("/api/kitchen/material-requests", KitchenDeletePlanner.MaterialRequest, KitchenPermissions.Delete.MaterialRequests),
        ("/api/kitchen/returns", KitchenDeletePlanner.Return, KitchenPermissions.Delete.MaterialReturns),
        ("/api/kitchen/write-offs", KitchenDeletePlanner.WriteOff, KitchenPermissions.Delete.MaterialWriteOffs),
        ("/api/kitchen/extras", KitchenDeletePlanner.Extra, KitchenPermissions.Delete.Extras),
        ("/api/kitchen/meal-batches", KitchenDeletePlanner.Batch, KitchenPermissions.Delete.MealWaste),
        ("/api/kitchen/meal-distributions", KitchenDeletePlanner.Distribution, KitchenPermissions.Delete.MealDistributions),
        ("/api/kitchen/meal-waste", KitchenDeletePlanner.Waste, KitchenPermissions.Delete.MealWaste),
        ("/api/kitchen/operational-plans", KitchenDeletePlanner.OperationalPlan, KitchenPermissions.Delete.Plans),
        ("/api/kitchen/meal-plans", KitchenDeletePlanner.MealPlan, KitchenPermissions.Delete.Plans),
        ("/api/kitchen/destinations", KitchenDeletePlanner.Destination, KitchenPermissions.Delete.Masters),
        ("/api/kitchen/meal-categories", KitchenDeletePlanner.Category, KitchenPermissions.Delete.Meals),
        ("/api/kitchen/recipe-versions", KitchenDeletePlanner.RecipeVersion, KitchenPermissions.Delete.Meals),
        ("/api/kitchen/meals", KitchenDeletePlanner.Meal, KitchenPermissions.Delete.Meals),
        ("/api/kitchen/season-sponsors", KitchenDeletePlanner.Sponsor, KitchenPermissions.Delete.Masters),
        ("/api/kitchen/seasons", KitchenDeletePlanner.Season, KitchenPermissions.Delete.Season),
        ("/api/kitchens", KitchenDeletePlanner.Kitchen, KitchenPermissions.Delete.Kitchen),
    ];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        foreach ((string route, string entity, string permission) in Resources)
        {
            app.MapGet(route + "/{id:guid}/delete-preview", async (Guid id, IQueryHandler<GetDeletePreviewQuery, DeletePreview> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetDeletePreviewQuery(entity, id), ct)).Match(Results.Ok, r => r.ToProblem()))
                .WithTags("Kitchen.Delete")
                .RequirePermission(permission);
            app.MapDelete(route + "/{id:guid}", async (Guid id, [FromBody] DeleteRequest r, ICommandHandler<DeleteKitchenRecordCommand, DeletionResult> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new DeleteKitchenRecordCommand(entity, id, r.Reason, r.Cascade, r.Token), ct)).Match(Results.Ok, p => p.ToProblem()))
                .WithTags("Kitchen.Delete")
                .RequirePermission(permission);
        }

        RouteGroupBuilder log = app.MapGroup("/api/kitchen/deletion-log").WithTags("Kitchen.Delete");
        log.MapGet("/", async (IQueryHandler<GetDeletionLogQuery, IReadOnlyList<DeletionLogItem>> handler, CancellationToken ct,
            Guid? kitchenId = null, string? entity = null, Guid? entityId = null) =>
            (await handler.HandleAsync(new GetDeletionLogQuery(kitchenId, entity, entityId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Kitchens.View);
        log.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetDeletionLogEntryQuery, DeletionLogEntry> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetDeletionLogEntryQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Kitchens.View);
    }
}
