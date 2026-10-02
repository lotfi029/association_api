using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.WriteOffs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K6. Material write-offs - Draft then Confirm. No separate <c>.Update</c>
/// permission (N8's own asymmetry) - line management is gated on <c>.Create</c>. KFIX-1/F12 added
/// a Draft-only Cancel, gated on the same <c>.Create</c> permission for the identical reason.</summary>
internal sealed class MaterialWriteOffEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder writeOffs = app.MapGroup("/api/material-write-offs").WithTags("Kitchen.MaterialWriteOffs");

        writeOffs.MapGet("/", async (
            IQueryHandler<GetMaterialWriteOffsQuery, IReadOnlyList<MaterialWriteOffSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<MaterialWriteOffSummary>> result = await handler.HandleAsync(new GetMaterialWriteOffsQuery(kitchenId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialWriteOffs.View);

        writeOffs.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetMaterialWriteOffQuery, MaterialWriteOffDetail> handler, CancellationToken ct) =>
        {
            Result<MaterialWriteOffDetail> result = await handler.HandleAsync(new GetMaterialWriteOffQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialWriteOffs.View);

        writeOffs.MapPost("/", async (
            CreateMaterialWriteOffCommand command, ICommandHandler<CreateMaterialWriteOffCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/material-write-offs/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialWriteOffs.Create);

        writeOffs.MapPost("/{id:guid}/lines", async (
            Guid id, AddMaterialWriteOffLineRequest request, ICommandHandler<AddMaterialWriteOffLineCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(
                new AddMaterialWriteOffLineCommand(id, request.ProductId, request.SourceBatchId, request.WarehouseId, request.Quantity), ct);
            return result.Match(lineId => Results.Created($"/api/material-write-offs/{id}/lines/{lineId}", new { id = lineId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialWriteOffs.Create);

        writeOffs.MapDelete("/lines/{lineId:guid}", async (
            Guid lineId, ICommandHandler<RemoveMaterialWriteOffLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveMaterialWriteOffLineCommand(lineId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialWriteOffs.Create);

        writeOffs.MapPut("/{id:guid}/confirm", async (
            Guid id, ICommandHandler<ConfirmMaterialWriteOffCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ConfirmMaterialWriteOffCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialWriteOffs.Confirm);

        writeOffs.MapPut("/{id:guid}/cancel", async (
            Guid id, ICommandHandler<CancelMaterialWriteOffCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelMaterialWriteOffCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialWriteOffs.Create);
    }

    private sealed record AddMaterialWriteOffLineRequest(Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity);
}
