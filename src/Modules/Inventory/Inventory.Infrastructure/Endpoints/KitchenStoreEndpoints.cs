using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Warehouses;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>KS-A1 (S9): the kitchen-store overview, the dashboard shown in both the inventory and the
/// kitchen module - reachable with either module's read permission; the warehouse scope decides which
/// stores appear.</summary>
internal sealed class KitchenStoreEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder stores = app.MapGroup("/api/inventory/kitchen-stores").WithTags("Inventory.KitchenStores");

        stores.MapGet("/overview", async (
            IQueryHandler<GetKitchenStoreOverviewQuery, KitchenStoreOverview> handler, CancellationToken ct, Guid? kitchenId = null) =>
        {
            Result<KitchenStoreOverview> result = await handler.HandleAsync(new GetKitchenStoreOverviewQuery(kitchenId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Stock.View, KitchenPermissions.Store.View);
    }
}
