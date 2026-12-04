using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KH: the kitchen home and its decisions. Both read for a holder of Kitchen.Dashboard.View or Kitchen.Production.View;
/// what each part shows is narrowed further by the caller's other permissions (money by Costing.View, a decision by who can act).</summary>
internal sealed class HomeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder r = app.MapGroup("/api/kitchen").WithTags("Kitchen.Home");

        r.MapGet("/home", async (IQueryHandler<GetKitchenHomeQuery, KitchenHome> handler, CancellationToken ct, Guid? warehouseId = null, DateOnly? date = null) =>
            (await handler.HandleAsync(new GetKitchenHomeQuery(warehouseId, date), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequireAnyPermission(KitchenPermissions.Dashboard.View, KitchenPermissions.Production.View);

        r.MapGet("/decisions", async (IQueryHandler<GetKitchenDecisionsQuery, KitchenDecisions> handler, CancellationToken ct, Guid? warehouseId = null) =>
            (await handler.HandleAsync(new GetKitchenDecisionsQuery(warehouseId), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequireAnyPermission(KitchenPermissions.Dashboard.View, KitchenPermissions.Production.View);
    }
}
