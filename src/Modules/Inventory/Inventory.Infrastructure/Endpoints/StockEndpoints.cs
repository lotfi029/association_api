using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Stock;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>N2's own minimal slice - see <see cref="GetStockQuery"/>'s doc comment for why this
/// exists now rather than waiting for N9.</summary>
internal sealed class StockEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) => app.MapGet("/api/inventory/stock", async (
                                                                   IQueryHandler<GetStockQuery, StockListPage> handler, CancellationToken ct,
                                                                   Guid? warehouseId = null, Guid? supplierId = null, int page = 0, int pageSize = 50) =>
                                                               {
                                                                   Result<StockListPage> result = await handler.HandleAsync(new GetStockQuery(warehouseId, supplierId, page, pageSize), ct);
                                                                   return result.Match(Results.Ok, r => r.ToProblem());
                                                               }).WithTags("Inventory.Stock").RequirePermission(InventoryPermissions.Stock.View);
}
