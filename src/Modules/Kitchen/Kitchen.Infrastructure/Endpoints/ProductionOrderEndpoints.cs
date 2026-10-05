using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Contracts.Production;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K7. Production orders - Draft (lines auto-generated from the meal's own recipe), then
/// Produce or Cancel. No separate <c>.Update</c> permission (N8's own asymmetry) - line management
/// is gated on <c>.Create</c>.</summary>
internal sealed class ProductionOrderEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder orders = app.MapGroup("/api/production-orders").WithTags("Kitchen.Production");

        orders.MapGet("/", async (
            IQueryHandler<GetProductionOrdersQuery, IReadOnlyList<ProductionOrderSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<ProductionOrderSummary>> result = await handler.HandleAsync(new GetProductionOrdersQuery(kitchenId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.View);

        orders.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetProductionOrderQuery, ProductionOrderDetail> handler, CancellationToken ct) =>
        {
            Result<ProductionOrderDetail> result = await handler.HandleAsync(new GetProductionOrderQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.View);

        orders.MapPost("/", async (
            CreateProductionOrderCommand command, ICommandHandler<CreateProductionOrderCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/production-orders/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.Create);

        orders.MapPut("/lines/{lineId:guid}", async (
            Guid lineId, UpdateProductionOrderLineQuantityRequest request, ICommandHandler<UpdateProductionOrderLineQuantityCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateProductionOrderLineQuantityCommand(lineId, request.ActualQty), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.Create);

        orders.MapPut("/{id:guid}/produce", async (
            Guid id, ICommandHandler<ProduceProductionOrderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ProduceProductionOrderCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.Produce);

        orders.MapPut("/{id:guid}/cancel", async (
            Guid id, ICommandHandler<CancelProductionOrderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelProductionOrderCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.Cancel);

        // KW-A (K6, R2): exactly one of ?materialRequestId= or ?planId=.
        orders.MapPost("/re-request", async (
            ICommandHandler<ReRequestMaterialsCommand, ReleasePlanResult> handler, CancellationToken ct,
            Guid? materialRequestId = null, Guid? planId = null) =>
        {
            Result<ReleasePlanResult> result = await handler.HandleAsync(new ReRequestMaterialsCommand(materialRequestId, planId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Approve);

        // KS-A2 (P2): override an open order's sponsor.
        orders.MapPut("/{id:guid}/sponsor", async (
            Guid id, SetProductionOrderSponsorRequest request, ICommandHandler<SetProductionOrderSponsorCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetProductionOrderSponsorCommand(id, request.SponsorSupplierId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.Create);

        // KS-A2 (P14): AwaitingPurchase only - request the materials once the purchase is in.
        orders.MapPost("/{id:guid}/request-materials", async (
            Guid id, ICommandHandler<RequestProductionMaterialsCommand, ReleasePlanResult> handler, CancellationToken ct) =>
        {
            Result<ReleasePlanResult> result = await handler.HandleAsync(new RequestProductionMaterialsCommand(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Production.Create);
    }

    private sealed record UpdateProductionOrderLineQuantityRequest(decimal ActualQty);

    private sealed record SetProductionOrderSponsorRequest(Guid? SponsorSupplierId);
}
