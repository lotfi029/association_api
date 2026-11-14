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

/// <summary>KV2-K5 (plan §C.6 "Planning"): the season planning overview, meal plans, operational plans and the schedule.
/// Gates: <c>Kitchen.Plans.View</c> reads; Create creates; Update edits, target and missed reason; Approve approves and
/// cancels.</summary>
internal sealed class PlanningEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder k = app.MapGroup("/api/kitchen").WithTags("Kitchen.Planning");

        k.MapGet("/seasons/{id:guid}/planning", async (Guid id, IQueryHandler<GetSeasonPlanningQuery, SeasonPlanning> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSeasonPlanningQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.View);
        k.MapGet("/schedule", async (DateOnly from, DateOnly to, IQueryHandler<GetScheduleQuery, IReadOnlyList<ScheduleItem>> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null) =>
            (await handler.HandleAsync(new GetScheduleQuery(kitchenId, seasonId, from, to), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.View);

        // Meal plans (MP-1…4, MP-6).
        k.MapPost("/meal-plans", async (CreateMealPlanCommand command, ICommandHandler<CreateMealPlanCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/meal-plans/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.Create);
        k.MapGet("/meal-plans/{id:guid}", async (Guid id, IQueryHandler<GetMealPlanQuery, MealPlanRow> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMealPlanQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.View);
        k.MapGet("/meal-plans/{id:guid}/history", async (Guid id, IQueryHandler<GetMealPlanHistoryQuery, IReadOnlyList<PlanHistoryItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMealPlanHistoryQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.View);
        k.MapPut("/meal-plans/{id:guid}/target", async (Guid id, SetMealPlanTargetRequest r, ICommandHandler<SetMealPlanTargetCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetMealPlanTargetCommand(id, r.Target, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.Update);

        // Operational plans (OP-1…8).
        k.MapGet("/operational-plans", async (IQueryHandler<GetOperationalPlansQuery, IReadOnlyList<OperationalPlanSummary>> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, string? status = null, DateOnly? from = null, DateOnly? to = null) =>
            (await handler.HandleAsync(new GetOperationalPlansQuery(kitchenId, seasonId, mealId, status, from, to), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.View);
        k.MapGet("/operational-plans/{id:guid}", async (Guid id, IQueryHandler<GetOperationalPlanQuery, OperationalPlanDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetOperationalPlanQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.View);
        k.MapGet("/operational-plans/{id:guid}/history", async (Guid id, IQueryHandler<GetOperationalPlanHistoryQuery, IReadOnlyList<PlanHistoryItem>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetOperationalPlanHistoryQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.View);
        k.MapPost("/operational-plans", async (CreateOperationalPlanCommand command, ICommandHandler<CreateOperationalPlanCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/operational-plans/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.Create);
        k.MapPut("/operational-plans/{id:guid}", async (Guid id, UpdateOperationalPlanRequest r, ICommandHandler<UpdateOperationalPlanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new UpdateOperationalPlanCommand(id, r.NameAr, r.PlannedQty, r.FromDate, r.ToDate, r.Description), ct))
                .Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.Update);
        k.MapPost("/operational-plans/{id:guid}/approve", async (Guid id, ICommandHandler<ApproveOperationalPlanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ApproveOperationalPlanCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.Approve);
        k.MapPost("/operational-plans/{id:guid}/cancel", async (Guid id, ReasonRequest r, ICommandHandler<CancelOperationalPlanCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelOperationalPlanCommand(id, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.Approve);
        k.MapPut("/operational-plans/{id:guid}/missed-reason", async (Guid id, SetMissedReasonRequest r, ICommandHandler<SetMissedReasonCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetMissedReasonCommand(id, r.Reason, r.Text), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Plans.Update);
    }
}
