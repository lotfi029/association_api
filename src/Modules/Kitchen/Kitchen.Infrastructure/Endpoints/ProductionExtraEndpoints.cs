using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KX (FR-017, plan §3): extra materials on a production order under <c>/api/kitchen/extras</c>, plus the
/// "meals of the current production" lookup. Route permission (403) → kitchen scope (404; an approver's is org-wide, C1) →
/// state (409).</summary>
internal sealed class ProductionExtraEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder extras = app.MapGroup("/api/kitchen/extras").WithTags("Kitchen.Extras");

        extras.MapPost("/preview", async (
            PreviewProductionExtraQuery query, IQueryHandler<PreviewProductionExtraQuery, ProductionExtraPreview> handler, CancellationToken ct) =>
        {
            Result<ProductionExtraPreview> result = await handler.HandleAsync(query, ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Extras.Create);

        extras.MapPost("/", async (
            CreateProductionExtraCommand command, ICommandHandler<CreateProductionExtraCommand, ProductionExtraCreated> handler, CancellationToken ct) =>
        {
            Result<ProductionExtraCreated> result = await handler.HandleAsync(command, ct);
            return result.Match(created => Results.Created($"/api/kitchen/extras/{created.Id}", created), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Extras.Create);

        extras.MapGet("/", async (
            IQueryHandler<GetProductionExtrasQuery, IReadOnlyList<ProductionExtraSummary>> handler, HttpContext http, CancellationToken ct,
            string? status = null, Guid? kitchenId = null, Guid? planId = null, Guid? productionOrderId = null, Guid? mealId = null,
            DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<ProductionExtraSummary>> result = await handler.HandleAsync(
                new GetProductionExtrasQuery(status, kitchenId, planId, productionOrderId, mealId, from, to, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Extras.View);

        extras.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetProductionExtraQuery, ProductionExtraDetail> handler, CancellationToken ct) =>
        {
            Result<ProductionExtraDetail> result = await handler.HandleAsync(new GetProductionExtraQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Extras.View);

        app.MapGet("/api/kitchen/lookups/production-meals", async (
            IQueryHandler<GetProductionMealsQuery, IReadOnlyList<ProductionMealItem>> handler, CancellationToken ct,
            Guid? planId = null, Guid? productionOrderId = null) =>
        {
            Result<IReadOnlyList<ProductionMealItem>> result = await handler.HandleAsync(new GetProductionMealsQuery(planId, productionOrderId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Kitchen.Extras").RequirePermission(KitchenPermissions.Extras.View);
    }
}
