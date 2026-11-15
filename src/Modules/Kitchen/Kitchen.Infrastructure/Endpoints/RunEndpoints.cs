using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2-K7 (plan §C.6 "Runs", "Materials"): runs (preview, confirm, list), the line card, close-out / close-short, returns
/// and write-offs. Gates: Production.View reads runs and the card; Production.Produce confirms a run and closes a line out;
/// Production.Cancel closes a line short; MaterialReturns.View/Confirm; MaterialWriteOffs.View/Create/Confirm.</summary>
internal sealed class RunEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder k = app.MapGroup("/api/kitchen").WithTags("Kitchen.Runs");

        k.MapGet("/production-lines/{id:guid}/run-preview", async (Guid id, IQueryHandler<GetRunPreviewQuery, RunPreview> handler, CancellationToken ct, int? servings = null) =>
            (await handler.HandleAsync(new GetRunPreviewQuery(id, servings), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/production-lines/{id:guid}/card", async (Guid id, IQueryHandler<GetProductionLineCardQuery, ProductionLineCard> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionLineCardQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPost("/production-lines/{id:guid}/close-out", async (Guid id, CloseOutRequest r, ICommandHandler<CloseOutProductionLineCommand, ProductionLineSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CloseOutProductionLineCommand(id, r.Dispositions), ct)).Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Produce);
        k.MapPost("/production-lines/{id:guid}/close-short", async (Guid id, CloseShortRequest r, ICommandHandler<CloseShortProductionLineCommand, ProductionLineSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CloseShortProductionLineCommand(id, r.Reason, r.Dispositions), ct)).Match(Results.Ok, p => p.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Cancel);

        k.MapGet("/production-runs", async (IQueryHandler<GetProductionRunsQuery, IReadOnlyList<ProductionRunSummary>> handler, CancellationToken ct, Guid? kitchenId = null, Guid? lineId = null) =>
            (await handler.HandleAsync(new GetProductionRunsQuery(kitchenId, lineId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapGet("/production-runs/{id:guid}", async (Guid id, IQueryHandler<GetProductionRunQuery, ProductionRunSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetProductionRunQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.View);
        k.MapPost("/production-runs", async (ConfirmProductionRunCommand command, ICommandHandler<ConfirmProductionRunCommand, ProductionRunSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(x => Results.Created($"/api/kitchen/production-runs/{x.Id}", x), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.Production.Produce);

        k.MapGet("/returns", async (IQueryHandler<GetKitchenReturnsQuery, IReadOnlyList<KitchenReturnSummary>> handler, CancellationToken ct, Guid? kitchenId = null, Guid? lineId = null) =>
            (await handler.HandleAsync(new GetKitchenReturnsQuery(kitchenId, lineId), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialReturns.View);
        k.MapPost("/returns", async (CreateKitchenReturnCommand command, ICommandHandler<CreateKitchenReturnCommand, KitchenReturnSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(x => Results.Created($"/api/kitchen/returns/{x.Id}", x), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialReturns.Confirm);

        k.MapGet("/write-offs", async (IQueryHandler<GetMaterialWriteOffsQuery, IReadOnlyList<MaterialWriteOffSummary>> handler, CancellationToken ct,
            Guid? kitchenId = null, Guid? lineId = null, string? status = null) =>
            (await handler.HandleAsync(new GetMaterialWriteOffsQuery(kitchenId, lineId, status), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialWriteOffs.View);
        k.MapGet("/write-offs/{id:guid}", async (Guid id, IQueryHandler<GetMaterialWriteOffQuery, MaterialWriteOffSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMaterialWriteOffQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialWriteOffs.View);
        k.MapPost("/write-offs", async (CreateMaterialWriteOffCommand command, ICommandHandler<CreateMaterialWriteOffCommand, Guid> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(id => Results.Created($"/api/kitchen/write-offs/{id}", new { id }), r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialWriteOffs.Create);
        k.MapPost("/write-offs/{id:guid}/confirm", async (Guid id, ICommandHandler<ConfirmMaterialWriteOffCommand, MaterialWriteOffSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ConfirmMaterialWriteOffCommand(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialWriteOffs.Confirm);
        k.MapPost("/write-offs/{id:guid}/cancel", async (Guid id, ICommandHandler<CancelMaterialWriteOffCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new CancelMaterialWriteOffCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(KitchenPermissions.MaterialWriteOffs.Create);
    }
}
