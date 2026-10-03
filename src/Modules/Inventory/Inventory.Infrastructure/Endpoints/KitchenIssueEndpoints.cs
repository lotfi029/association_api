using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.KitchenIssues;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>K5. Raw-material issues from Inventory to a kitchen - warehouse-scoped throughout, the
/// same shape as Receiving/Distribution/Transfers. No separate <c>.Update</c> permission (N8's own
/// asymmetry) - line management is gated on <c>.Create</c>.</summary>
internal sealed class KitchenIssueEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder issues = app.MapGroup("/api/inventory/kitchen-issues").WithTags("Inventory.KitchenIssues");

        issues.MapGet("/", async (
            IQueryHandler<GetKitchenIssuesQuery, IReadOnlyList<KitchenIssueSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, Guid? kitchenId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<KitchenIssueSummary>> result = await handler.HandleAsync(new GetKitchenIssuesQuery(warehouseId, kitchenId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenIssues.View, KitchenPermissions.Store.View);

        issues.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetKitchenIssueQuery, KitchenIssueDetail> handler, CancellationToken ct) =>
        {
            Result<KitchenIssueDetail> result = await handler.HandleAsync(new GetKitchenIssueQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenIssues.View, KitchenPermissions.Store.View);

        issues.MapPost("/", async (
            CreateKitchenIssueCommand command, ICommandHandler<CreateKitchenIssueCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/inventory/kitchen-issues/{id}", new { id }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenIssues.Create, KitchenPermissions.Store.Operate);

        issues.MapPost("/{id:guid}/items", async (
            Guid id, AddKitchenIssueItemRequest request, ICommandHandler<AddKitchenIssueItemCommand, IReadOnlyList<Guid>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<Guid>> result = await handler.HandleAsync(
                new AddKitchenIssueItemCommand(id, request.ProductId, request.Quantity, request.OverrideBatchId), ct);
            return result.Match(ids => Results.Ok(new { itemIds = ids }), r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenIssues.Create, KitchenPermissions.Store.Operate);

        issues.MapDelete("/items/{itemId:guid}", async (
            Guid itemId, ICommandHandler<RemoveKitchenIssueItemCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveKitchenIssueItemCommand(itemId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenIssues.Create, KitchenPermissions.Store.Operate);

        issues.MapPut("/{id:guid}/confirm", async (
            Guid id, ICommandHandler<ConfirmKitchenIssueCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ConfirmKitchenIssueCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAnyPermission(InventoryPermissions.KitchenIssues.Confirm, KitchenPermissions.Store.Operate);

        issues.MapPut("/{id:guid}/cancel", async (
            Guid id, CancelKitchenIssueRequest request, ICommandHandler<CancelKitchenIssueCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelKitchenIssueCommand(id, request.Reason), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.KitchenIssues.Cancel);
    }

    private sealed record AddKitchenIssueItemRequest(Guid ProductId, decimal Quantity, Guid? OverrideBatchId);

    private sealed record CancelKitchenIssueRequest(string Reason);
}
