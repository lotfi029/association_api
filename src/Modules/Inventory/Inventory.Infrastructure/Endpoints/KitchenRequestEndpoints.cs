using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.KitchenRequests;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>K4. Inventory's own read of Kitchen's open material requests - the set a Storekeeper/
/// InventoryManager picks a request from to issue against (K5).</summary>
internal sealed class KitchenRequestEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/inventory/kitchen-requests", async (
            IQueryHandler<GetOpenKitchenRequestsQuery, OpenKitchenRequestPage> handler, CancellationToken ct,
            Guid? kitchenId = null, int page = 0, int pageSize = 20) =>
        {
            Result<OpenKitchenRequestPage> result = await handler.HandleAsync(new GetOpenKitchenRequestsQuery(kitchenId, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenIssues.View, KitchenPermissions.Store.View);

        // KXF-6 (P7): one request by id, any status except Draft - the list's gate and scope.
        app.MapGet("/api/inventory/kitchen-requests/{id:guid}", async (
            Guid id, IQueryHandler<GetKitchenRequestQuery, OpenKitchenRequestItem> handler, CancellationToken ct) =>
        {
            Result<OpenKitchenRequestItem> result = await handler.HandleAsync(new GetKitchenRequestQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenIssues.View, KitchenPermissions.Store.View);
    }
}
