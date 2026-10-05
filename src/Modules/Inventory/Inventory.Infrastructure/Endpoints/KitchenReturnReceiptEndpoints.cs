using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.KitchenReturns;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>K6b. Receipts created by Kitchen's own <c>MaterialsReturnedFromKitchenHandler</c> -
/// Inventory's own explicit confirmation that returned materials physically arrived.
/// Warehouse-scoped throughout.</summary>
internal sealed class KitchenReturnReceiptEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder receipts = app.MapGroup("/api/inventory/kitchen-return-receipts").WithTags("Inventory.KitchenReturns");

        receipts.MapGet("/", async (
            IQueryHandler<GetKitchenReturnReceiptsQuery, IReadOnlyList<KitchenReturnReceiptSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, Guid? kitchenId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<KitchenReturnReceiptSummary>> result = await handler.HandleAsync(new GetKitchenReturnReceiptsQuery(warehouseId, kitchenId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.KitchenReturns.View);

        receipts.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetKitchenReturnReceiptQuery, KitchenReturnReceiptDetail> handler, CancellationToken ct) =>
        {
            Result<KitchenReturnReceiptDetail> result = await handler.HandleAsync(new GetKitchenReturnReceiptQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.KitchenReturns.View);

        receipts.MapPut("/{id:guid}/receive", async (
            Guid id, ReceiveKitchenReturnReceiptRequest request, ICommandHandler<ReceiveKitchenReturnReceiptCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ReceiveKitchenReturnReceiptCommand(id, request.Items, request.DiscrepancyReason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenReturns.Receive, KitchenPermissions.Store.Operate);
    }

    private sealed record ReceiveKitchenReturnReceiptRequest(IReadOnlyList<ReceiveKitchenReturnReceiptItemInput>? Items, string? DiscrepancyReason);
}
