using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Returns;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K6b (D-KIT-17/18). Material returns from a kitchen back to Inventory - Draft, then
/// Confirm or Cancel. No separate <c>.Update</c> permission (N8's own asymmetry) - line management
/// is gated on <c>.Create</c>.</summary>
internal sealed class KitchenMaterialReturnEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder returns = app.MapGroup("/api/material-returns").WithTags("Kitchen.MaterialReturns");

        returns.MapGet("/", async (
            IQueryHandler<GetMaterialReturnsQuery, IReadOnlyList<MaterialReturnSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<MaterialReturnSummary>> result = await handler.HandleAsync(new GetMaterialReturnsQuery(kitchenId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialReturns.View);

        returns.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetMaterialReturnQuery, MaterialReturnDetail> handler, CancellationToken ct) =>
        {
            Result<MaterialReturnDetail> result = await handler.HandleAsync(new GetMaterialReturnQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialReturns.View);

        returns.MapPost("/", async (
            CreateMaterialReturnCommand command, ICommandHandler<CreateMaterialReturnCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/material-returns/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialReturns.Create);

        returns.MapPost("/{id:guid}/lines", async (
            Guid id, AddMaterialReturnLineRequest request, ICommandHandler<AddMaterialReturnLineCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(
                new AddMaterialReturnLineCommand(id, request.ProductId, request.SourceBatchId, request.WarehouseId, request.Quantity), ct);
            return result.Match(lineId => Results.Created($"/api/material-returns/{id}/lines/{lineId}", new { id = lineId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialReturns.Create);

        returns.MapDelete("/lines/{lineId:guid}", async (
            Guid lineId, ICommandHandler<RemoveMaterialReturnLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveMaterialReturnLineCommand(lineId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialReturns.Create);

        returns.MapPut("/{id:guid}/confirm", async (
            Guid id, ICommandHandler<ConfirmMaterialReturnCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ConfirmMaterialReturnCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialReturns.Confirm);

        returns.MapPut("/{id:guid}/cancel", async (
            Guid id, ICommandHandler<CancelMaterialReturnCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelMaterialReturnCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialReturns.Cancel);
    }

    private sealed record AddMaterialReturnLineRequest(Guid ProductId, Guid SourceBatchId, Guid WarehouseId, decimal Quantity);
}
