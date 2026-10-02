using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Purchasing;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>KS-A2 (P8): purchase orders. Reads <c>Inventory.PurchaseOrders.View</c> OR
/// <c>Kitchen.Store.View</c>; writes <c>.Manage</c> OR <c>Kitchen.Store.Operate</c> - kitchen users reach only
/// kitchen-store POs in their scope (the warehouse guard), and only in the modes that allow them.</summary>
internal sealed class PurchaseOrderEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder orders = app.MapGroup("/api/inventory/purchase-orders").WithTags("Inventory.PurchaseOrders");

        orders.MapGet("/", async (
            IQueryHandler<GetPurchaseOrdersQuery, IReadOnlyList<PurchaseOrderSummary>> handler, HttpContext http, CancellationToken ct,
            string? status = null, Guid? warehouseId = null, string? kind = null, Guid? kitchenId = null, Guid? supplierId = null, string? source = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<PurchaseOrderSummary>> result = await handler.HandleAsync(
                new GetPurchaseOrdersQuery(status, warehouseId, kind, kitchenId, supplierId, source, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.View, KitchenPermissions.Store.View);

        orders.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetPurchaseOrderQuery, PurchaseOrderDetail> handler, CancellationToken ct) =>
        {
            Result<PurchaseOrderDetail> result = await handler.HandleAsync(new GetPurchaseOrderQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.View, KitchenPermissions.Store.View);

        orders.MapPost("/", async (
            CreatePurchaseOrderCommand command, ICommandHandler<CreatePurchaseOrderCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/purchase-orders/{id}", new { id }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Store.Operate);

        orders.MapPut("/{id:guid}", async (
            Guid id, UpdateHeaderRequest request, ICommandHandler<UpdatePurchaseOrderHeaderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdatePurchaseOrderHeaderCommand(id, request.WarehouseId, request.SupplierId, request.Notes), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Store.Operate);

        orders.MapPost("/{id:guid}/lines", async (
            Guid id, LineRequest request, ICommandHandler<AddPurchaseOrderLineCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddPurchaseOrderLineCommand(id, request.ProductId, request.Quantity, request.Notes), ct);
            return result.Match(lineId => Results.Created($"/api/inventory/purchase-orders/{id}", new { id = lineId }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Store.Operate);

        orders.MapPut("/lines/{lineId:guid}", async (
            Guid lineId, LineUpdateRequest request, ICommandHandler<UpdatePurchaseOrderLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdatePurchaseOrderLineCommand(lineId, request.Quantity, request.Notes), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Store.Operate);

        orders.MapDelete("/lines/{lineId:guid}", async (
            Guid lineId, ICommandHandler<RemovePurchaseOrderLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemovePurchaseOrderLineCommand(lineId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Store.Operate);

        orders.MapPut("/{id:guid}/send", async (
            Guid id, ICommandHandler<SendPurchaseOrderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SendPurchaseOrderCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Store.Operate);

        orders.MapPut("/{id:guid}/cancel", async (
            Guid id, CancelRequest request, ICommandHandler<CancelPurchaseOrderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelPurchaseOrderCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Store.Operate);

        // FIX-1 (A1): close a partially received PO with what arrived.
        orders.MapPost("/{id:guid}/close-short", async (
            Guid id, CloseShortRequest? request, ICommandHandler<ClosePurchaseOrderShortCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ClosePurchaseOrderShortCommand(id, request?.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Store.Operate);
    }

    private sealed record UpdateHeaderRequest(Guid WarehouseId, Guid? SupplierId, string? Notes);

    private sealed record LineRequest(Guid ProductId, decimal Quantity, string? Notes);

    private sealed record LineUpdateRequest(decimal Quantity, string? Notes);

    private sealed record CancelRequest(string Reason);

    private sealed record CloseShortRequest(string? Reason);
}
