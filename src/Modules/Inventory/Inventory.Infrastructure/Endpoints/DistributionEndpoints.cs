using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

internal sealed class DistributionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder distributions = app.MapGroup("/api/inventory/distributions").WithTags("Inventory.Distributions");

        distributions.MapGet("/", async (
            IQueryHandler<GetDistributionsQuery, IReadOnlyList<DistributionSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, Guid? familyId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<DistributionSummary>> result = await handler.HandleAsync(new GetDistributionsQuery(warehouseId, supplierId, familyId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.View);

        // DS-A (A5/A6): the sources with stock in a warehouse, and the batch rows one source allows.
        distributions.MapGet("/sources", async (
            Guid warehouseId, IQueryHandler<GetDistributionSourcesQuery, IReadOnlyList<DistributionSourceItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<DistributionSourceItem>> result = await handler.HandleAsync(new GetDistributionSourcesQuery(warehouseId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.View);

        distributions.MapGet("/available-stock", async (
            Guid warehouseId, IQueryHandler<GetDistributionAvailableStockQuery, IReadOnlyList<AvailableStockRow>> handler, CancellationToken ct,
            string? source = null, Guid? supplierId = null, Guid? productId = null) =>
        {
            Result<IReadOnlyList<AvailableStockRow>> result = await handler.HandleAsync(
                new GetDistributionAvailableStockQuery(warehouseId, source, supplierId, productId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.View);

        distributions.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetDistributionQuery, DistributionDetail> handler, CancellationToken ct) =>
        {
            Result<DistributionDetail> result = await handler.HandleAsync(new GetDistributionQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.View);

        // FC A1 (F3): a family's distribution history - /by-family is canonical, /by-beneficiary kept as an alias.
        foreach (string path in new[] { "/by-family/{familyId:guid}", "/by-beneficiary/{familyId:guid}" })
        {
            distributions.MapGet(path, async (
                Guid familyId, IQueryHandler<GetBeneficiaryDistributionHistoryQuery, IReadOnlyList<DistributionSummary>> handler, HttpContext http, CancellationToken ct, int? page = null, int? pageSize = null) =>
            {
                Result<IReadOnlyList<DistributionSummary>> result = await handler.HandleAsync(new GetBeneficiaryDistributionHistoryQuery(familyId, page, pageSize), ct);
                return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
            }).RequirePermission(InventoryPermissions.Distributions.View);
        }

        distributions.MapPost("/", async (
            CreateDistributionCommand command, ICommandHandler<CreateDistributionCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/distributions/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.Create);

        distributions.MapPut("/{id:guid}", async (
            Guid id, UpdateDistributionHeaderRequest request, ICommandHandler<UpdateDistributionHeaderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateDistributionHeaderCommand(
                id, request.FamilyId, request.WarehouseId, request.DistributionDate, request.Notes, request.Source, request.SupplierId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.Update);

        distributions.MapPost("/{id:guid}/items", async (
            Guid id, AddDistributionItemRequest request, ICommandHandler<AddDistributionItemCommand, IReadOnlyList<Guid>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<Guid>> result = await handler.HandleAsync(new AddDistributionItemCommand(
                id, request.ProductId, request.Quantity, request.OverrideBatchId), ct);
            return result.Match(ids => Results.Ok(new { itemIds = ids }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.Update);

        distributions.MapDelete("/items/{itemId:guid}", async (
            Guid itemId, ICommandHandler<RemoveDistributionItemCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveDistributionItemCommand(itemId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.Update);

        distributions.MapPut("/{id:guid}/confirm", async (
            Guid id, ICommandHandler<ConfirmDistributionCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ConfirmDistributionCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.Confirm);

        distributions.MapPut("/{id:guid}/cancel", async (
            Guid id, CancelDistributionRequest request, ICommandHandler<CancelDistributionCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelDistributionCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.Cancel);

        distributions.MapPost("/{id:guid}/proof", async (
            Guid id, IFormFile file, IOptions<FileStorageOptions> fileOptions,
            ICommandHandler<UploadDistributionProofCommand, Guid> handler, CancellationToken ct) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), fileOptions.Value.MaxUploadBytes, ct);
            if (content is null)
            {
                return Results.Problem(statusCode: 413, title: "File too large");
            }

            Result<Guid> result = await handler.HandleAsync(new UploadDistributionProofCommand(id, content, file.FileName), ct);
            return result.Match(fileId => Results.Ok(new { id = fileId }), r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.AttachProof).DisableAntiforgery();

        distributions.MapDelete("/{id:guid}/proof", async (
            Guid id, ICommandHandler<RemoveDistributionProofCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveDistributionProofCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Distributions.AttachProof);
    }

    private sealed record UpdateDistributionHeaderRequest(
        Guid FamilyId, Guid WarehouseId, DateOnly DistributionDate, string? Notes, string? Source = "Any", Guid? SupplierId = null);

    private sealed record AddDistributionItemRequest(Guid ProductId, decimal Quantity, Guid? OverrideBatchId);

    private sealed record CancelDistributionRequest(string Reason);
}
