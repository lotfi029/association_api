using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K9. Production planning - Draft, then Approve, then manual Close. Line management is
/// gated on <c>.Update</c> (a genuine third permission shape, unlike N8's asymmetry elsewhere in
/// this module - Plans has a real, separate Update permission). Shortage-request generation and
/// order generation are both Approved-only, gated on <c>.Approve</c> (the plan's own doc comment:
/// there is no separate permission for either).</summary>
internal sealed class ProductionPlanEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder plans = app.MapGroup("/api/production-plans").WithTags("Kitchen.Plans");

        plans.MapGet("/", async (
            IQueryHandler<GetProductionPlansQuery, IReadOnlyList<ProductionPlanSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<ProductionPlanSummary>> result = await handler.HandleAsync(new GetProductionPlansQuery(kitchenId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.View);

        plans.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetProductionPlanQuery, ProductionPlanDetail> handler, CancellationToken ct) =>
        {
            Result<ProductionPlanDetail> result = await handler.HandleAsync(new GetProductionPlanQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.View);

        plans.MapGet("/{id:guid}/requirements", async (
            Guid id, IQueryHandler<GetProductionPlanRequirementsQuery, IReadOnlyList<ProductionPlanRequirementItem>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<ProductionPlanRequirementItem>> result = await handler.HandleAsync(new GetProductionPlanRequirementsQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.View);

        plans.MapPost("/", async (
            CreateProductionPlanCommand command, ICommandHandler<CreateProductionPlanCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/production-plans/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Create);

        plans.MapPut("/{id:guid}", async (
            Guid id, UpdateProductionPlanHeaderRequest request, ICommandHandler<UpdateProductionPlanHeaderCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdateProductionPlanHeaderCommand(id, request.PlanDate), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Update);

        plans.MapPost("/{id:guid}/lines", async (
            Guid id, AddProductionPlanLineRequest request, ICommandHandler<AddProductionPlanLineCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new AddProductionPlanLineCommand(id, request.MealId, request.PlannedServings), ct);
            return result.Match(lineId => Results.Created($"/api/production-plans/{id}/lines/{lineId}", new { id = lineId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Update);

        plans.MapDelete("/lines/{lineId:guid}", async (
            Guid lineId, ICommandHandler<RemoveProductionPlanLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveProductionPlanLineCommand(lineId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Update);

        plans.MapPut("/{id:guid}/approve", async (
            Guid id, ICommandHandler<ApproveProductionPlanCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ApproveProductionPlanCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Approve);

        plans.MapPut("/{id:guid}/close", async (
            Guid id, ICommandHandler<CloseProductionPlanCommand, ClosePlanResult> handler, CancellationToken ct) =>
        {
            Result<ClosePlanResult> result = await handler.HandleAsync(new CloseProductionPlanCommand(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Approve);

        plans.MapPost("/{id:guid}/generate-request", async (
            Guid id, ICommandHandler<GenerateShortageRequestCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(new GenerateShortageRequestCommand(id), ct);
            return result.Match(requestId => Results.Ok(new { id = requestId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Approve);

        plans.MapPost("/{id:guid}/generate-orders", async (
            Guid id, ICommandHandler<GenerateProductionOrdersCommand, IReadOnlyList<Guid>> handler, CancellationToken ct) =>
        {
            Result<IReadOnlyList<Guid>> result = await handler.HandleAsync(new GenerateProductionOrdersCommand(id), ct);
            return result.Match(orderIds => Results.Ok(new { orderIds }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Approve);

        // KW-A (K4): release = approve (if Draft) + orders + submitted shortfall request, one step. KS-A2
        // (P13): or a purchase order when something is missing from the kitchen store (?storeWarehouseId=).
        plans.MapPost("/{id:guid}/release", async (
            Guid id, Guid? storeWarehouseId, ICommandHandler<ReleaseProductionPlanCommand, ReleasePlanResult> handler, CancellationToken ct) =>
        {
            Result<ReleasePlanResult> result = await handler.HandleAsync(new ReleaseProductionPlanCommand(id, storeWarehouseId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Plans.Approve);
    }

    private sealed record UpdateProductionPlanHeaderRequest(DateOnly PlanDate);

    private sealed record AddProductionPlanLineRequest(Guid MealId, int PlannedServings);
}
