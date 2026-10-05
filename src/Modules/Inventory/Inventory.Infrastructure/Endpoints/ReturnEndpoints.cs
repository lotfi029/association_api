using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Returns;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>No <c>Inventory.Returns.Update</c> permission is declared (FR-PER-INV-001) - Draft
/// authoring (header, lines) is gated on <c>.Create</c> throughout.</summary>
internal sealed class ReturnEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder returns = app.MapGroup("/api/inventory/returns").WithTags("Inventory.Returns");

        returns.MapGet("/", async (
            IQueryHandler<GetReturnsQuery, IReadOnlyList<ReturnSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, string? status = null, string? kind = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<ReturnSummary>> result = await handler.HandleAsync(new GetReturnsQuery(warehouseId, supplierId, status, kind, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Returns.View);

        returns.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetReturnQuery, ReturnDetail> handler, CancellationToken ct) =>
        {
            Result<ReturnDetail> result = await handler.HandleAsync(new GetReturnQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Returns.View);

        returns.MapPost("/", async (
            CreateReturnCommand command, ICommandHandler<CreateReturnCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/returns/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Returns.Create);

        returns.MapPost("/{id:guid}/items", async (
            Guid id, AddReturnItemRequest request, ICommandHandler<AddReturnItemCommand, IReadOnlyList<Guid>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<Guid>> result = await handler.HandleAsync(new AddReturnItemCommand(id, request.ProductId, request.Quantity, request.BatchId), ct);
            return result.Match(ids => Results.Ok(new { itemIds = ids }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Returns.Create);

        returns.MapDelete("/items/{itemId:guid}", async (
            Guid itemId, ICommandHandler<RemoveReturnItemCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveReturnItemCommand(itemId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Returns.Create);

        returns.MapPut("/{id:guid}/confirm", async (
            Guid id, ICommandHandler<ConfirmReturnCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ConfirmReturnCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Returns.Confirm);

        returns.MapPut("/{id:guid}/cancel", async (
            Guid id, CancelReturnRequest request, ICommandHandler<CancelReturnCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelReturnCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Returns.Cancel);
    }

    private sealed record AddReturnItemRequest(Guid ProductId, decimal Quantity, Guid? BatchId);

    private sealed record CancelReturnRequest(string Reason);
}
