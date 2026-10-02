using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>No <c>Inventory.Adjustments.Update</c> permission is declared (FR-PER-INV-001) -
/// Draft authoring (header, lines) is gated on <c>.Create</c> throughout.</summary>
internal sealed class AdjustmentEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder adjustments = app.MapGroup("/api/inventory/adjustments").WithTags("Inventory.Adjustments");

        adjustments.MapGet("/", async (
            IQueryHandler<GetAdjustmentsQuery, IReadOnlyList<AdjustmentSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, string? status = null, string? kind = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<AdjustmentSummary>> result = await handler.HandleAsync(new GetAdjustmentsQuery(warehouseId, supplierId, status, kind, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Adjustments.View, KitchenPermissions.Store.View);

        adjustments.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetAdjustmentQuery, AdjustmentDetail> handler, CancellationToken ct) =>
        {
            Result<AdjustmentDetail> result = await handler.HandleAsync(new GetAdjustmentQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Adjustments.View, KitchenPermissions.Store.View);

        adjustments.MapPost("/", async (
            CreateAdjustmentCommand command, ICommandHandler<CreateAdjustmentCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/adjustments/{id}", new { id }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Adjustments.Create, KitchenPermissions.Store.Operate);

        adjustments.MapPost("/{id:guid}/items", async (
            Guid id, AddAdjustmentItemRequest request, ICommandHandler<AddAdjustmentItemCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddAdjustmentItemCommand(id, request.ProductId, request.BatchId, request.CountedQuantity), ct);
            return result.Match(itemId => Results.Created($"/api/inventory/adjustments/{id}/items/{itemId}", new { id = itemId }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Adjustments.Create, KitchenPermissions.Store.Operate);

        adjustments.MapDelete("/items/{itemId:guid}", async (
            Guid itemId, ICommandHandler<RemoveAdjustmentItemCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveAdjustmentItemCommand(itemId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Adjustments.Create, KitchenPermissions.Store.Operate);

        adjustments.MapPut("/{id:guid}/confirm", async (
            Guid id, ICommandHandler<ConfirmAdjustmentCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ConfirmAdjustmentCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Adjustments.Confirm, KitchenPermissions.Store.Operate);

        // RV3 (INV-F6): discard a Draft (status Cancelled). Gated like editing the Draft - adjustments have no
        // Cancel permission (N8's asymmetry).
        adjustments.MapPut("/{id:guid}/cancel", async (
            Guid id, ICommandHandler<CancelAdjustmentCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelAdjustmentCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Adjustments.Create, KitchenPermissions.Store.Operate);
    }

    /// <summary><see cref="BatchId"/> is null for an untracked product's line (INV-FIX-2/C5(b)).</summary>
    private sealed record AddAdjustmentItemRequest(Guid ProductId, Guid? BatchId, decimal CountedQuantity);
}
