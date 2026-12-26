using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Files;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.MealsOut;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2-K8 (plan §C.6 "Meals out"): meal batches, meal distributions (approve, dispatch, deliver, cancel) and meal waste.
/// Gates: Stock.View reads batches; MealDistributions.View/Create/Confirm (approve, dispatch, deliver)/Cancel; MealWaste.View/Create.</summary>
internal sealed class MealOutEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder k = app.MapGroup("/api/kitchen").WithTags("Kitchen.MealsOut");

        k.MapGet("/meal-batches", async (IQueryHandler<GetMealBatchesQuery, IReadOnlyList<MealBatchSummary>> handler, CancellationToken ct,
            Guid? mealId = null, Guid? lineId = null, string? status = null, int? expiringWithinHours = null) =>
            (await handler.HandleAsync(new GetMealBatchesQuery(mealId, lineId, status, expiringWithinHours), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Stock.View);
        k.MapGet("/meal-batches/{id:guid}", async (Guid id, IQueryHandler<GetMealBatchQuery, MealBatchSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMealBatchQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Stock.View);

        k.MapGet("/meal-distributions", async (IQueryHandler<GetMealDistributionsQuery, IReadOnlyList<MealDistributionSummary>> handler, CancellationToken ct,
            string? status = null, string? mode = null, Guid? supplierId = null, bool? createdByMe = null) =>
            (await handler.HandleAsync(new GetMealDistributionsQuery(status, mode, supplierId, createdByMe), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.View);
        k.MapGet("/meal-distributions/{id:guid}", async (Guid id, IQueryHandler<GetMealDistributionQuery, MealDistributionSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMealDistributionQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.View);
        k.MapPost("/meal-distributions", async (CreateMealDistributionCommand command, ICommandHandler<CreateMealDistributionCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/meal-distributions/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Create);
        // NOAPP: a Draft distribution is dispatched («صرف») in one step; an older Approved one too.
        ApprovalGone.Map(k, "/meal-distributions/{id:guid}/approve", "POST /api/kitchen/meal-distributions/{id}/dispatch");
        k.MapPost("/meal-distributions/{id:guid}/dispatch", async (Guid id, ICommandHandler<DispatchMealDistributionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new DispatchMealDistributionCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Confirm);
        k.MapPost("/meal-distributions/{id:guid}/deliver", async (Guid id, DeliverRequest r, ICommandHandler<DeliverMealDistributionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new DeliverMealDistributionCommand(id, r.ActualDate, r.ReceiverName, r.Lines, r.ShortfallReason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Confirm);
        k.MapPut("/meal-distributions/{id:guid}/proof", async (
            Guid id, IFormFile file, ICommandHandler<UploadMealDistributionProofCommand> handler, CancellationToken ct) =>
        {
            byte[]? content = await BoundedStreamReader.ReadAsync(file.OpenReadStream(), 10L * 1024 * 1024, ct);
            // null = over 10 MB; the handler reports it after its scope (404) and status (409) checks.
            return (await handler.HandleAsync(new UploadMealDistributionProofCommand(id, content, file.FileName), ct)).Match(Results.NoContent, p => p.ToProblem());
        }).RequirePermission(KitchenPermissions.MealDistributions.Confirm).DisableAntiforgery();
        k.MapGet("/meal-distributions/{id:guid}/proof", async (Guid id, IQueryHandler<GetMealDistributionProofQuery, MealDistributionProofFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMealDistributionProofQuery(id), ct)).Match(f => Results.File(f.FullPath, f.ContentType, f.FileName), p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.View);
        k.MapPost("/meal-distributions/{id:guid}/cancel", async (Guid id, MealDistributionReason r, ICommandHandler<CancelMealDistributionCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelMealDistributionCommand(id, r.Reason), ct)).Match(Results.NoContent, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Cancel);

        k.MapGet("/meal-waste", async (IQueryHandler<GetMealWasteQuery, IReadOnlyList<MealWasteSummary>> handler, CancellationToken ct, Guid? mealBatchId = null, Guid? lineId = null) =>
            (await handler.HandleAsync(new GetMealWasteQuery(mealBatchId, lineId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealWaste.View);
        k.MapPost("/meal-waste", async (CreateMealWasteCommand command, HttpRequest http, ICommandHandler<CreateMealWasteCommand, Guid> handler, CancellationToken ct) =>
            (await RequestKeyHeader.SendAsync(http, key => handler.HandleAsync(command with { RequestKey = key }, ct)))
                .Match(id => Results.Created($"/api/kitchen/meal-waste/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MealWaste.Create);

        // Production rework (D10): ready servings of a line into a warehouse («نقل إلى مخزن») and back («إرجاع للمطبخ»).
        k.MapPost("/production-lines/{id:guid}/meals/to-warehouse", async (
            Guid id, MoveMealsToWarehouseRequest r, HttpRequest http, ICommandHandler<MoveMealsToWarehouseCommand, MealStockMove> handler, CancellationToken ct) =>
            (await RequestKeyHeader.SendAsync(http, key => handler.HandleAsync(new MoveMealsToWarehouseCommand(id, r.Quantity, r.WarehouseId, r.Notes, key), ct)))
                .Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Confirm);
        k.MapPost("/production-lines/{id:guid}/meals/from-warehouse", async (
            Guid id, MoveMealsToWarehouseRequest r, HttpRequest http, ICommandHandler<ReturnMealsToKitchenCommand, MealStockMove> handler, CancellationToken ct) =>
            (await RequestKeyHeader.SendAsync(http, key => handler.HandleAsync(new ReturnMealsToKitchenCommand(id, r.Quantity, r.WarehouseId, r.Notes, key), ct)))
                .Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.MealDistributions.Confirm);
    }
}
