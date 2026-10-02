using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Transfers;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>No <c>Inventory.Transfers.Update</c> permission is declared (FR-PER-INV-001) - Draft
/// authoring (header, lines) is gated on <c>.Create</c> throughout.</summary>
internal sealed class TransferEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder transfers = app.MapGroup("/api/inventory/transfers").WithTags("Inventory.Transfers");

        transfers.MapGet("/", async (
            IQueryHandler<GetTransfersQuery, IReadOnlyList<TransferSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, string? status = null, string? kind = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<TransferSummary>> result = await handler.HandleAsync(new GetTransfersQuery(warehouseId, supplierId, status, kind, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Transfers.View, KitchenPermissions.Store.View);

        transfers.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetTransferQuery, TransferDetail> handler, CancellationToken ct) =>
        {
            Result<TransferDetail> result = await handler.HandleAsync(new GetTransferQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Transfers.View, KitchenPermissions.Store.View);

        transfers.MapPost("/", async (
            CreateTransferCommand command, ICommandHandler<CreateTransferCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/transfers/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Transfers.Create);

        transfers.MapPost("/{id:guid}/items", async (
            Guid id, AddTransferItemRequest request, ICommandHandler<AddTransferItemCommand, IReadOnlyList<Guid>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<Guid>> result = await handler.HandleAsync(new AddTransferItemCommand(id, request.ProductId, request.Quantity), ct);
            return result.Match(ids => Results.Ok(new { itemIds = ids }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Transfers.Create);

        transfers.MapDelete("/items/{itemId:guid}", async (
            Guid itemId, ICommandHandler<RemoveTransferItemCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveTransferItemCommand(itemId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Transfers.Create);

        transfers.MapPut("/{id:guid}/dispatch", async (
            Guid id, ICommandHandler<DispatchTransferCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DispatchTransferCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Transfers.Dispatch);

        transfers.MapPut("/{id:guid}/receive", async (
            Guid id, ReceiveTransferRequest request, ICommandHandler<ReceiveTransferCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ReceiveTransferCommand(id, request.Items, request.DiscrepancyReason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.Transfers.Receive, KitchenPermissions.Store.Operate);

        transfers.MapPut("/{id:guid}/cancel", async (
            Guid id, ICommandHandler<CancelTransferCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelTransferCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Transfers.Cancel);
    }

    private sealed record AddTransferItemRequest(Guid ProductId, decimal Quantity);

    private sealed record ReceiveTransferRequest(IReadOnlyList<ReceiveTransferItem> Items, string? DiscrepancyReason);
}
