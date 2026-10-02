using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Deliveries;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K6. Deliveries created by K5's own event handler - the Kitchen side's own confirmation
/// that raw materials physically arrived. Kitchen-scoped throughout.</summary>
internal sealed class KitchenDeliveryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder deliveries = app.MapGroup("/api/kitchen-deliveries").WithTags("Kitchen.Deliveries");

        deliveries.MapGet("/", async (
            IQueryHandler<GetKitchenDeliveriesQuery, IReadOnlyList<KitchenDeliverySummary>> handler, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<KitchenDeliverySummary>> result = await handler.HandleAsync(new GetKitchenDeliveriesQuery(kitchenId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Deliveries.View);

        deliveries.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetKitchenDeliveryQuery, KitchenDeliveryDetail> handler, CancellationToken ct) =>
        {
            Result<KitchenDeliveryDetail> result = await handler.HandleAsync(new GetKitchenDeliveryQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Deliveries.View);

        deliveries.MapPut("/{id:guid}/receive", async (
            Guid id, ReceiveKitchenDeliveryRequest request, ICommandHandler<ReceiveKitchenDeliveryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ReceiveKitchenDeliveryCommand(id, request.Lines, request.DiscrepancyReason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Deliveries.Receive);
    }

    private sealed record ReceiveKitchenDeliveryRequest(IReadOnlyList<ReceiveKitchenDeliveryLineInput>? Lines, string? DiscrepancyReason);
}
