using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.StockEntries;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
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
            Guid? stockSourceSupplierId = null, Guid? supplierId = null, Guid? unitOfMeasureId = null) =>
        {
            Result<AllocationPreview> result = await handler.HandleAsync(
                new GetAllocationPreviewQuery(warehouseId, productId, quantity, purpose, stockSource, stockSourceSupplierId, supplierId, unitOfMeasureId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.View, KitchenPermissions.Store.View);

        // INV2-S5: the Family issue's stock-source picker (the old distribution sources / available-stock reads, unchanged).
        entries.MapGet("/sources", async (
            Guid warehouseId, IQueryHandler<GetStockSourcesQuery, IReadOnlyList<StockSourceItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<StockSourceItem>> result = await handler.HandleAsync(new GetStockSourcesQuery(warehouseId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.StockEntries.View);

        entries.MapGet("/available-stock", async (
            Guid warehouseId, IQueryHandler<GetAvailableStockQuery, IReadOnlyList<AvailableStockRow>> handler, CancellationToken ct,
            string? source = null, Guid? supplierId = null, Guid? productId = null) =>
        {
            Result<IReadOnlyList<AvailableStockRow>> result = await handler.HandleAsync(new GetAvailableStockQuery(warehouseId, source, supplierId, productId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.StockEntries.View);

        // INV2-S5 review R-1: a family's org-wide issue history (the old /distributions/by-family read, ported).
        entries.MapGet("/by-family/{familyId:guid}", async (
            Guid familyId, IQueryHandler<GetFamilyIssueHistoryQuery, IReadOnlyList<FamilyIssueHistoryItem>> handler, HttpContext http,
            CancellationToken ct, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<FamilyIssueHistoryItem>> result = await handler.HandleAsync(new GetFamilyIssueHistoryQuery(familyId, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.StockEntries.View);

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

        entries.MapPost("/{id:guid}/receive", async (
            Guid id, ReceiveStockEntryRequest? request, ICommandHandler<ReceiveStockEntryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ReceiveStockEntryCommand(id, request?.Items, request?.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Receive, KitchenPermissions.Store.Operate);

        entries.MapPost("/{id:guid}/cancel", async (
            Guid id, CancelStockEntryRequest request, ICommandHandler<CancelStockEntryCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelStockEntryCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Cancel, KitchenPermissions.Store.Operate);

        entries.MapPost("/{id:guid}/amend", async (
            Guid id, ICommandHandler<AmendStockEntryCommand, StockEntryCreated> handler, CancellationToken ct) =>
        {
            Result<StockEntryCreated> result = await handler.HandleAsync(new AmendStockEntryCommand(id), ct);
            return result.Match(created => Results.Created($"/api/inventory/stock-entries/{created.Id}", created), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Create, KitchenPermissions.Store.Operate);

        entries.MapPost("/{id:guid}/attachments", async (
            Guid id, IFormFile file, [FromForm] string? kind, IOptions<FileStorageOptions> fileOptions,
            ICommandHandler<UploadStockEntryAttachmentCommand, Guid> handler, CancellationToken ct) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Results.Problem(statusCode: 413, title: "File too large");
            }

            Result<Guid> result = await handler.HandleAsync(new UploadStockEntryAttachmentCommand(id, kind ?? "Proof", content, file.FileName), ct);
            return result.Match(attachmentId => Results.Ok(new { id = attachmentId }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Attach, KitchenPermissions.Store.Operate).DisableAntiforgery();

        entries.MapDelete("/{id:guid}/attachments/{attachmentId:guid}", async (
            Guid id, Guid attachmentId, ICommandHandler<RemoveStockEntryAttachmentCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveStockEntryAttachmentCommand(id, attachmentId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.Attach, KitchenPermissions.Store.Operate);

        entries.MapGet("/{id:guid}/attachments/{attachmentId:guid}/download", async (
            Guid id, Guid attachmentId, IQueryHandler<GetStockEntryAttachmentFileQuery, StockEntryAttachmentFile> handler, CancellationToken ct) =>
        {
            Result<StockEntryAttachmentFile> result = await handler.HandleAsync(new GetStockEntryAttachmentFileQuery(id, attachmentId), ct);
            return result.Match(f => Results.File(f.FullPath, f.ContentType, f.FileName), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.StockEntries.View, KitchenPermissions.Store.View);

        // D2: the warehouse's "incoming transfers wait for a receive" flag (warehouse administration, org-wide).
        app.MapPut("/api/inventory/warehouses/{id:guid}/require-receiving", async (
            Guid id, RequireReceivingRequest request, ICommandHandler<SetWarehouseRequireReceivingCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SetWarehouseRequireReceivingCommand(id, request.RequireReceiving), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).WithTags("Inventory.Warehouses").RequirePermission(InventoryPermissions.Warehouses.Update);
    }

    private sealed record ReceiveStockEntryRequest(IReadOnlyList<ReceiveStockEntryItem>? Items, string? Reason);

    private sealed record CancelStockEntryRequest(string Reason);

    private sealed record RequireReceivingRequest(bool RequireReceiving);

    private sealed record CreateStockEntryRequest(StockEntryHeaderInput Header, IReadOnlyList<StockEntryLineInput>? Lines, bool Submit = false);

    private sealed record UpdateStockEntryRequest(StockEntryHeaderInput Header, IReadOnlyList<StockEntryLineInput>? Lines);
}
