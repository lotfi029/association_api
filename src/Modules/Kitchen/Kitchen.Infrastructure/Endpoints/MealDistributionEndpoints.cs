using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Distributions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>K8. Meal distributions - both modes (Beneficiaries, Bulk). Draft, then Confirm or
/// Cancel. No separate <c>.Update</c> permission (N8's own asymmetry) - line management is gated
/// on <c>.Create</c>.</summary>
internal sealed class MealDistributionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder distributions = app.MapGroup("/api/meal-distributions").WithTags("Kitchen.MealDistributions");

        distributions.MapGet("/", async (
            IQueryHandler<GetMealDistributionsQuery, IReadOnlyList<MealDistributionSummary>> handler, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, string? status = null, int? page = null, int? pageSize = null) =>
        {
            Result<IReadOnlyList<MealDistributionSummary>> result = await handler.HandleAsync(new GetMealDistributionsQuery(kitchenId, status, page, pageSize), ct);
            return result.Match(list => ListResults.Ok(list, http), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.View);

        distributions.MapGet("/{id:guid}", async (
            Guid id, IQueryHandler<GetMealDistributionQuery, MealDistributionDetail> handler, CancellationToken ct) =>
        {
            Result<MealDistributionDetail> result = await handler.HandleAsync(new GetMealDistributionQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.View);

        // B1.2-6: KFIX-1 §1's own replay proof - every allocation row across every line of this
        // distribution.
        distributions.MapGet("/{id:guid}/allocations", async (
            Guid id, IQueryHandler<GetMealDistributionAllocationsQuery, IReadOnlyList<MealDistributionAllocationItem>> handler,
            CancellationToken ct) =>
        {
            Result<IReadOnlyList<MealDistributionAllocationItem>> result =
                await handler.HandleAsync(new GetMealDistributionAllocationsQuery(id), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.View);

        distributions.MapPost("/", async (
            CreateMealDistributionCommand command, ICommandHandler<CreateMealDistributionCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(command, ct);
            return result.Match(id => Results.Created($"/api/meal-distributions/{id}", new { id }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.Create);

        distributions.MapPost("/{id:guid}/lines", async (
            Guid id, AddMealDistributionLineRequest request, ICommandHandler<AddMealDistributionLineCommand, Guid> handler, CancellationToken ct) =>
        {
            Result<Guid> result = await handler.HandleAsync(
                new AddMealDistributionLineCommand(id, request.MealId, request.Qty, request.BeneficiaryId), ct);
            return result.Match(lineId => Results.Created($"/api/meal-distributions/{id}/lines/{lineId}", new { id = lineId }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.Create);

        distributions.MapDelete("/lines/{lineId:guid}", async (
            Guid lineId, ICommandHandler<RemoveMealDistributionLineCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new RemoveMealDistributionLineCommand(lineId), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.Create);

        distributions.MapPut("/{id:guid}/confirm", async (
            Guid id, ICommandHandler<ConfirmMealDistributionCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new ConfirmMealDistributionCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.Confirm);

        distributions.MapPut("/{id:guid}/cancel", async (
            Guid id, ICommandHandler<CancelMealDistributionCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new CancelMealDistributionCommand(id), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.Cancel);
    }

    private sealed record AddMealDistributionLineRequest(Guid MealId, int Qty, Guid? BeneficiaryId);
}
