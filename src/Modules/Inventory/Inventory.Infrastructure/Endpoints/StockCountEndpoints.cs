using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.StockCounts;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>INV2 plan §2.6/§2.7: <c>/api/inventory/stock-counts</c>. Writes admit <c>Kitchen.Store.Operate</c> like the old
/// adjustment routes; the handler's G5 gate narrows it to the kitchen side of a kitchen store.</summary>
internal sealed class StockCountEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder counts = app.MapGroup("/api/inventory/stock-counts").WithTags("Inventory.StockCounts");

        counts.MapGet("/", async (
            IQueryHandler<GetStockCountsQuery, StockCountPage> handler, CancellationToken ct, Guid? warehouseId = null, string? status = null,
            bool? isOpening = null, DateOnly? fromDate = null, DateOnly? toDate = null, string? q = null, int page = 1, int pageSize = 20) =>
        {
            Result<StockCountPage> result = await handler.HandleAsync(new GetStockCountsQuery(warehouseId, status, isOpening, fromDate, toDate, q, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockCounts.View, KitchenPermissions.Store.View);

        counts.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetStockCountQuery, StockCountDetail> handler, CancellationToken ct) =>
        {
            Result<StockCountDetail> result = await handler.HandleAsync(new GetStockCountQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockCounts.View, KitchenPermissions.Store.View);

        counts.MapPost("/", async (CreateStockCountCommand command, ICommandHandler<CreateStockCountCommand, StockCountCreated> handler, CancellationToken ct) =>
        {
            Result<StockCountCreated> result = await handler.HandleAsync(command, ct);
            return result.Match(created => Results.Created($"/api/inventory/stock-counts/{created.Id}", created), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockCounts.Create, KitchenPermissions.Store.Operate);

        counts.MapPut("/{id:guid}", async (Guid id, UpdateStockCountRequest request, ICommandHandler<UpdateStockCountCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(
                new UpdateStockCountCommand(id, request.CountDate, request.Reason, request.ReasonText, request.Notes, request.Lines ?? [], request.RemoveItemIds), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockCounts.Create, KitchenPermissions.Store.Operate);

        counts.MapDelete("/{id:guid}", async (Guid id, ICommandHandler<DeleteStockCountCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DeleteStockCountCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockCounts.Create, KitchenPermissions.Store.Operate);

        counts.MapPost("/{id:guid}/submit", async (Guid id, ICommandHandler<SubmitStockCountCommand, StockCountCreated> handler, CancellationToken ct) =>
        {
            Result<StockCountCreated> result = await handler.HandleAsync(new SubmitStockCountCommand(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockCounts.Submit, KitchenPermissions.Store.Operate);

        counts.MapPost("/{id:guid}/cancel", async (Guid id, CancelStockCountRequest request, ICommandHandler<CancelStockCountCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelStockCountCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockCounts.Submit, KitchenPermissions.Store.Operate);
    }

    private sealed record UpdateStockCountRequest(
        DateOnly CountDate, string Reason, string? ReasonText, string? Notes, IReadOnlyList<StockCountLineInput>? Lines, IReadOnlyList<Guid>? RemoveItemIds);

    private sealed record CancelStockCountRequest(string Reason);
}
