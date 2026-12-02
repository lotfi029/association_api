using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Dev;
using Kitchen.Contracts.MealsOut;
using Kitchen.Contracts.Planning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2: Development-only routes the kv2 proofs drive (Admin: <c>Kitchen.Kitchens.OperateAll</c>). Not mapped in any
/// other environment - a Production host answers 404 (proved in K5).</summary>
internal sealed class KitchenDevEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!app.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            return;
        }

        RouteGroupBuilder dev = app.MapGroup("/api/kitchen/dev").WithTags("Kitchen.Dev").ExcludeFromDescription();

        dev.MapPost("/stock", async (KitchenDevStockCommand command, ICommandHandler<KitchenDevStockCommand, KitchenDevStockResult> handler, CancellationToken ct) =>
        {
            Result<KitchenDevStockResult> result = await handler.HandleAsync(command, ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.OperateAll);

        // KV2-K5 (D-13): production stand-in until K6/K7.
        dev.MapPost("/production", async (KitchenDevProductionCommand command, ICommandHandler<KitchenDevProductionCommand, KitchenDevProductionResult> handler, CancellationToken ct) =>
        {
            Result<KitchenDevProductionResult> result = await handler.HandleAsync(command, ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.OperateAll);

        // KD-8: a main warehouse → kitchen store transfer for a line (proof fixture; the user routes only buy what is missing).
        dev.MapPost("/line-transfer", async (KitchenDevLineTransferCommand command, ICommandHandler<KitchenDevLineTransferCommand, Kitchen.Contracts.Production.MaterialRequestSummary> handler, CancellationToken ct) =>
        {
            Result<Kitchen.Contracts.Production.MaterialRequestSummary> result = await handler.HandleAsync(command, ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.OperateAll);

        // KV2-K8 (MB-6): the meal expiry job's logic as of an instant.
        dev.MapPost("/jobs/meal-expiry", async (DateTime asOfUtc, ICommandHandler<RunMealExpiryCommand, int> handler, CancellationToken ct) =>
        {
            Result<int> result = await handler.HandleAsync(new RunMealExpiryCommand(asOfUtc.ToUniversalTime()), ct);
            return result.Match(wasted => Results.Ok(new { wasted }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.OperateAll);

        // KV2-K5 (D7): the plan-end job's logic as of a date.
        dev.MapPost("/jobs/plan-end", async (DateOnly asOf, ICommandHandler<RunPlanEndCommand, int> handler, CancellationToken ct) =>
        {
            Result<int> result = await handler.HandleAsync(new RunPlanEndCommand(asOf), ct);
            return result.Match(changed => Results.Ok(new { changed }), r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Kitchens.OperateAll);
    }
}
