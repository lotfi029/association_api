using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Stock;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K2's own minimal slice - proves <c>ApplyKitchenScope</c> against a real HTTP round
/// trip, matching N2's own <c>GET /api/inventory/stock</c> precedent. The full stock query
/// surface is K10's job.</summary>
internal sealed class KitchenStockEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/kitchen/stock", async (
            IQueryHandler<GetKitchenStockQuery, IReadOnlyList<KitchenStockItem>> handler, CancellationToken ct, Guid? kitchenId = null) =>
        {
            Result<IReadOnlyList<KitchenStockItem>> result = await handler.HandleAsync(new GetKitchenStockQuery(kitchenId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Stock.View);
}
