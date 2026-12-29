using System.Text.Json.Serialization;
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

/// <summary>KS-A2 (P8): purchase orders. Reads <c>Inventory.PurchaseOrders.View</c> (KD-3: or the kitchen order permissions -
/// the handlers still scope), writes <c>.Manage</c>; KD-3 adds the kitchen approval and the send's finance approval. INV3 (C3): the
/// <c>Kitchen.Store.*</c> alternatives are gone with the kitchen deferral; the warehouse guard still scopes every order.</summary>
internal sealed class PurchaseOrderEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder orders = app.MapGroup("/api/inventory/purchase-orders").WithTags("Inventory.PurchaseOrders");

        orders.MapGet("/", async (
            IQueryHandler<GetPurchaseOrdersQuery, IReadOnlyList<PurchaseOrderSummary>> handler, HttpContext http, CancellationToken ct,
            string? status = null, Guid? warehouseId = null, string? kind = null, Guid? supplierId = null, string? source = null, int? page = null, int? pageSize = null, bool? kitchen = null,
            bool? createdByMe = null, string? search = null, bool? awaitingReceipt = null, DateOnly? from = null, DateOnly? to = null,
            Guid? itemId = null) =>
        {
            Result<IReadOnlyList<PurchaseOrderSummary>> result = await handler.HandleAsync(
                new GetPurchaseOrdersQuery(status, warehouseId, kind, supplierId, source, page, pageSize, kitchen, createdByMe, search, awaitingReceipt, from, to, itemId), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.View, KitchenPermissions.Purchases.Receive, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage);

        // association_docs#246: asked for by the suppliers page, whose column is only for who may read the inventory's orders.
        orders.MapGet("/awaiting-by-supplier", async (
            IQueryHandler<GetOrdersAwaitingBySupplierQuery, IReadOnlyList<SupplierOrdersAwaiting>> handler, CancellationToken ct, Guid[]? supplierIds = null) =>
        {
            Result<IReadOnlyList<SupplierOrdersAwaiting>> result = await handler.HandleAsync(new GetOrdersAwaitingBySupplierQuery(supplierIds), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.PurchaseOrders.View);

        orders.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetPurchaseOrderQuery, PurchaseOrderDetail> handler, CancellationToken ct) =>
        {
            Result<PurchaseOrderDetail> result = await handler.HandleAsync(new GetPurchaseOrderQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.View, KitchenPermissions.Purchases.Receive, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage);

        // PO-6S (G2/G3): the order's money - its Finance documents and the paying fund's balance (Finance readers only).
        orders.MapGet("/{id:guid}/money", async (
            Guid id, IQueryHandler<GetPurchaseOrderMoneyQuery, PurchaseOrderMoney> handler, CancellationToken ct) =>
        {
            Result<PurchaseOrderMoney> result = await handler.HandleAsync(new GetPurchaseOrderMoneyQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(global::Finance.Contracts.FinancePermissions.Transactions.View);

        // association_docs#138: does the fund cover what remains to receive? Read like the order itself; it takes no amount from
        // the request, or a caller without the figures could find the balance by trying amounts.
        orders.MapGet("/{id:guid}/fund-check", async (
            Guid id, IQueryHandler<GetPurchaseOrderFundCheckQuery, PurchaseOrderFundCheck?> handler, CancellationToken ct) =>
        {
            Result<PurchaseOrderFundCheck?> result = await handler.HandleAsync(new GetPurchaseOrderFundCheckQuery(id), ct);
            return result.Match(check => check is null ? Results.NoContent() : Results.Ok(check), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.View, KitchenPermissions.Purchases.Receive, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage);

        orders.MapPost("/", async (
            CreatePurchaseOrderCommand command, ICommandHandler<CreatePurchaseOrderCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/purchase-orders/{id}", new { id }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Purchases.Manage); // PO-6S: the kitchen manages its warehouses' orders

        orders.MapPut("/{id:guid}", async (
            Guid id, UpdateHeaderRequest request, ICommandHandler<UpdatePurchaseOrderHeaderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdatePurchaseOrderHeaderCommand(
                id, request.WarehouseId, request.SupplierId, request.Notes, request.RequestedDeliveryDate, request.SetsRequestedDeliveryDate), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage); // KL-A3: the kitchen edits its unsent drafts

        orders.MapPost("/{id:guid}/lines", async (
            Guid id, LineRequest request, ICommandHandler<AddPurchaseOrderLineCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddPurchaseOrderLineCommand(id, request.ProductId, request.Quantity, request.Notes, request.UomId), ct);
            return result.Match(lineId => Results.Created($"/api/inventory/purchase-orders/{id}", new { id = lineId }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage); // KL-A3: the kitchen edits its unsent drafts

        orders.MapPut("/lines/{lineId:guid}", async (
            Guid lineId, LineUpdateRequest request, ICommandHandler<UpdatePurchaseOrderLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdatePurchaseOrderLineCommand(lineId, request.Quantity, request.Notes), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage); // KL-A3: the kitchen edits its unsent drafts

        orders.MapDelete("/lines/{lineId:guid}", async (
            Guid lineId, ICommandHandler<RemovePurchaseOrderLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemovePurchaseOrderLineCommand(lineId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage); // KL-A3: the kitchen edits its unsent drafts

        // APPROVALS-REMOVED: no separate hand-over to finance - the order is sent in one step.
        ApprovalGone.Map(orders, "/{id:guid}/send-for-approval", "PUT /api/inventory/purchase-orders/{id}/send");

        orders.MapPut("/{id:guid}/send", async (
            Guid id, ICommandHandler<SendPurchaseOrderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SendPurchaseOrderCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage); // APPROVALS-REMOVED: one step by whoever edits the order

        // KPW: there is no kitchen approval any more.
        orders.MapPost("/{id:guid}/kitchen-approve", () => ApprovalGone.Result("PUT /api/inventory/purchase-orders/{id}/send"))
            .RequireAuthorization().ExcludeFromDescription();

        orders.MapPut("/{id:guid}/cancel", async (
            Guid id, CancelRequest request, ICommandHandler<CancelPurchaseOrderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelPurchaseOrderCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Purchases.Manage); // PO-6S: the kitchen manages its warehouses' orders

        // FIX-1 (A1): close a partially received PO with what arrived.
        orders.MapPost("/{id:guid}/close-short", async (
            Guid id, CloseShortRequest? request, ICommandHandler<ClosePurchaseOrderShortCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ClosePurchaseOrderShortCommand(id, request?.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.PurchaseOrders.Manage, KitchenPermissions.Purchases.Manage); // PO-6S: the kitchen manages its warehouses' orders
    }

    /// <summary>The JSON reader calls a setter only for a property the body has, so a body without
    /// <see cref="RequestedDeliveryDate"/> is told from one that sends null (association_docs#241).</summary>
    private sealed class UpdateHeaderRequest
    {
        public Guid WarehouseId { get; set; }
        public Guid? SupplierId { get; set; }
        public string? Notes { get; set; }

        public DateOnly? RequestedDeliveryDate
        {
            get;
            set
            {
                field = value;
                SetsRequestedDeliveryDate = true;
            }
        }

        [JsonIgnore]
        public bool SetsRequestedDeliveryDate { get; private set; }
    }

    /// <summary>INV3-W AF-9: <see cref="UomId"/> (the line unit; null = the item's stock unit) was dropped before.</summary>
    private sealed record LineRequest(Guid ProductId, decimal Quantity, string? Notes, Guid? UomId = null);

    private sealed record LineUpdateRequest(decimal Quantity, string? Notes);

    private sealed record CancelRequest(string Reason);

    private sealed record CloseShortRequest(string? Reason);
}
