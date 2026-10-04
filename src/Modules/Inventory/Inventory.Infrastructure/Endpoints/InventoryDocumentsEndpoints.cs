using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Documents;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>DA-1: <c>GET /api/inventory/documents</c> — the unified documents list (association_web design v2). The route
/// accepts any permission one of the six document lists accepts; the handler then includes only the kinds the caller may
/// read, each under the warehouse scope its own list applies.</summary>
internal sealed class InventoryDocumentsEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/api/inventory/documents", async (
            IQueryHandler<GetInventoryDocumentsQuery, InventoryDocumentPage> handler, CancellationToken ct,
            string? type = null, string? status = null, Guid? warehouseId = null, string? kind = null,
            DateOnly? from = null, DateOnly? to = null, string? search = null, int page = 1, int size = 50) =>
        {
            Result<InventoryDocumentPage> result = await handler.HandleAsync(
                new GetInventoryDocumentsQuery(type, status, warehouseId, kind, from, to, search, page, size), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        })
        .WithTags("Inventory.Documents")
        .RequireAnyPermission(
            InventoryPermissions.Receipts.View,
            InventoryPermissions.Distributions.View,
            InventoryPermissions.Transfers.View,
            InventoryPermissions.Adjustments.View,
            InventoryPermissions.Returns.View,
            InventoryPermissions.KitchenIssues.View,
            KitchenPermissions.Store.View);
}
