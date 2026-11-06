using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Receiving;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

internal sealed class ReceivingEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder receipts = app.MapGroup("/api/inventory/receipts").WithTags("Inventory.Receipts");

        receipts.MapGet("/", async (
            IQueryHandler<GetStockReceiptsQuery, IReadOnlyList<StockReceiptSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, string? status = null, string? kind = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<StockReceiptSummary>> result = await handler.HandleAsync(new GetStockReceiptsQuery(warehouseId, supplierId, status, kind, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.View, KitchenPermissions.Store.View);

        receipts.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetStockReceiptQuery, StockReceiptDetail> handler, CancellationToken ct) =>
        {
            Result<StockReceiptDetail> result = await handler.HandleAsync(new GetStockReceiptQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.View, KitchenPermissions.Store.View);

        receipts.MapPost("/", async (
            CreateStockReceiptCommand command, ICommandHandler<CreateStockReceiptCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/receipts/{id}", new { id }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.Create, KitchenPermissions.Store.Operate);

        receipts.MapPut("/{id:guid}", async (
            Guid id, UpdateReceiptHeaderRequest request, ICommandHandler<UpdateStockReceiptHeaderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateStockReceiptHeaderCommand(
                id, request.SupplierId, request.WarehouseId, request.ContributionKindId, request.ReceiptDate, request.ReferenceNumber, request.Notes), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.Update, KitchenPermissions.Store.Operate);

        receipts.MapPost("/{id:guid}/items", async (
            Guid id, AddReceiptItemRequest request, ICommandHandler<AddStockReceiptItemCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddStockReceiptItemCommand(
                id, request.ProductId, request.Quantity, request.BatchNumber, request.ExpiryDate, request.UnitValue, request.Notes, request.SerialNumbers), ct);
            return result.Match(itemId => Results.Created($"/api/inventory/receipts/{id}/items/{itemId}", new { id = itemId }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.Update, KitchenPermissions.Store.Operate);

        receipts.MapPut("/items/{itemId:guid}", async (
            Guid itemId, UpdateReceiptItemRequest request, ICommandHandler<UpdateStockReceiptItemCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateStockReceiptItemCommand(
                itemId, request.Quantity, request.BatchNumber, request.ExpiryDate, request.UnitValue, request.Notes, request.SerialNumbers), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.Update, KitchenPermissions.Store.Operate);

        receipts.MapDelete("/items/{itemId:guid}", async (
            Guid itemId, ICommandHandler<RemoveStockReceiptItemCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveStockReceiptItemCommand(itemId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.Update, KitchenPermissions.Store.Operate);

        receipts.MapPut("/{id:guid}/confirm", async (
            Guid id, ICommandHandler<ConfirmStockReceiptCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ConfirmStockReceiptCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.Confirm, KitchenPermissions.Store.Operate);

        receipts.MapPut("/{id:guid}/cancel", async (
            Guid id, CancelReceiptRequest request, ICommandHandler<CancelStockReceiptCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelStockReceiptCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Receipts.Cancel, KitchenPermissions.Store.Operate);
    }

    private sealed record UpdateReceiptHeaderRequest(
        Guid SupplierId, Guid WarehouseId, Guid ContributionKindId, DateOnly ReceiptDate, string? ReferenceNumber, string? Notes);

    private sealed record AddReceiptItemRequest(
        Guid ProductId, decimal Quantity, string? BatchNumber, DateOnly? ExpiryDate, decimal? UnitValue, string? Notes,
        IReadOnlyList<string>? SerialNumbers = null);

    private sealed record UpdateReceiptItemRequest(decimal Quantity, string? BatchNumber, DateOnly? ExpiryDate, decimal? UnitValue, string? Notes, IReadOnlyList<string>? SerialNumbers = null);

    private sealed record CancelReceiptRequest(string Reason);
}
