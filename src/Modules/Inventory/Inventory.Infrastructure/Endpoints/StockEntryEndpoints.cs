using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.StockEntries;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>INV2 plan §2.7. Every write route also admits <c>Kitchen.Store.Operate</c> (the old receipt and kitchen-issue
/// routes did); the handler's gate (<c>StockEntryAccess</c>) narrows it to the kitchen side of a kitchen store and the
/// kitchen-side purposes, and needs the inventory permission itself for every other purpose. Reads admit
/// <c>Kitchen.Store.View</c> the same way; warehouse scope narrows the rows.</summary>
internal sealed class StockEntryEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder entries = app.MapGroup("/api/inventory/stock-entries").WithTags("Inventory.StockEntries");

        entries.MapGet("/", async (
            IQueryHandler<GetStockEntriesQuery, StockEntryPage> handler, CancellationToken ct,
            string? type = null, string? purpose = null, string? status = null, Guid? warehouseId = null, Guid? supplierId = null,
            Guid? familyId = null, Guid? kitchenId = null, DateOnly? fromDate = null, DateOnly? toDate = null, string? q = null,
            int page = 1, int pageSize = 20) =>
        {
            Result<StockEntryPage> result = await handler.HandleAsync(
                new GetStockEntriesQuery(type, purpose, status, warehouseId, supplierId, familyId, kitchenId, fromDate, toDate, q, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.View, KitchenPermissions.Store.View);

        entries.MapGet("/allocation-preview", async (
            IQueryHandler<GetAllocationPreviewQuery, AllocationPreview> handler, CancellationToken ct,
            Guid warehouseId, Guid productId, decimal quantity, string? purpose = null, string? stockSource = null,
            Guid? stockSourceSupplierId = null, Guid? supplierId = null) =>
        {
            Result<AllocationPreview> result = await handler.HandleAsync(
                new GetAllocationPreviewQuery(warehouseId, productId, quantity, purpose, stockSource, stockSourceSupplierId, supplierId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.View, KitchenPermissions.Store.View);

        entries.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetStockEntryQuery, StockEntryDetail> handler, CancellationToken ct) =>
        {
            Result<StockEntryDetail> result = await handler.HandleAsync(new GetStockEntryQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.View, KitchenPermissions.Store.View);

        entries.MapPost("/", async (
            CreateStockEntryRequest request, ICommandHandler<CreateStockEntryCommand, StockEntryCreated> handler, CancellationToken ct) =>
        {
            Result<StockEntryCreated> result = await handler.HandleAsync(new CreateStockEntryCommand(request.Header, request.Lines ?? [], request.Submit), ct);
            return result.Match(created => Results.Created($"/api/inventory/stock-entries/{created.Id}", created), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Create, KitchenPermissions.Store.Operate);

        entries.MapPut("/{id:guid}", async (
            Guid id, UpdateStockEntryRequest request, ICommandHandler<UpdateStockEntryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateStockEntryCommand(id, request.Header, request.Lines ?? []), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Create, KitchenPermissions.Store.Operate);

        entries.MapDelete("/{id:guid}", async (Guid id, ICommandHandler<DeleteStockEntryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new DeleteStockEntryCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Create, KitchenPermissions.Store.Operate);

        entries.MapPost("/{id:guid}/submit", async (Guid id, ICommandHandler<SubmitStockEntryCommand, StockEntryCreated> handler, CancellationToken ct) =>
        {
            Result<StockEntryCreated> result = await handler.HandleAsync(new SubmitStockEntryCommand(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Submit, KitchenPermissions.Store.Operate);
    }

    private sealed record CreateStockEntryRequest(StockEntryHeaderInput Header, IReadOnlyList<StockEntryLineInput>? Lines, bool Submit = false);

    private sealed record UpdateStockEntryRequest(StockEntryHeaderInput Header, IReadOnlyList<StockEntryLineInput>? Lines);
}
