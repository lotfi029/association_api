using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Requests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K4. Material request lifecycle - kitchen-scoped throughout, except Reject (K0
/// disagreement 7).</summary>
internal sealed class MaterialRequestEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder requests = app.MapGroup("/api/material-requests").WithTags("Kitchen.MaterialRequests");

        requests.MapGet("/", async (
            IQueryHandler<GetMaterialRequestsQuery, IReadOnlyList<MaterialRequestSummary>> handler, HttpContext http, CancellationToken ct, Guid? kitchenId = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<MaterialRequestSummary>> result = await handler.HandleAsync(new GetMaterialRequestsQuery(kitchenId, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.View);

        requests.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetMaterialRequestQuery, MaterialRequestDetail> handler, CancellationToken ct) =>
        {
            Result<MaterialRequestDetail> result = await handler.HandleAsync(new GetMaterialRequestQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.View);

        requests.MapPost("/", async (
            CreateMaterialRequestCommand command, ICommandHandler<CreateMaterialRequestCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/material-requests/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.Create);

        requests.MapPost("/{id:guid}/lines", async (
            Guid id, AddLineRequest request, ICommandHandler<AddMaterialRequestLineCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(
                new AddMaterialRequestLineCommand(id, request.ProductId, request.RequestedQty), ct);
            return result.Match(lineId => Results.Created($"/api/material-requests/{id}/lines/{lineId}", new { id = lineId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.Create);

        requests.MapDelete("/lines/{lineId:guid}", async (
            Guid lineId, ICommandHandler<RemoveMaterialRequestLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveMaterialRequestLineCommand(lineId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.Create);

        requests.MapPut("/{id:guid}/submit", async (
            Guid id, ICommandHandler<SubmitMaterialRequestCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new SubmitMaterialRequestCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.Submit);

        requests.MapPut("/{id:guid}/cancel", async (
            Guid id, ICommandHandler<CancelMaterialRequestCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelMaterialRequestCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.Cancel);

        requests.MapPut("/{id:guid}/close", async (
            Guid id, ICommandHandler<CloseMaterialRequestCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CloseMaterialRequestCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.Cancel);

        requests.MapPut("/{id:guid}/reject", async (
            Guid id, RejectRequest request, ICommandHandler<RejectMaterialRequestCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RejectMaterialRequestCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MaterialRequests.Reject);
    }

    private sealed record AddLineRequest(Guid ProductId, decimal RequestedQty);

    private sealed record RejectRequest(string Reason);
}
