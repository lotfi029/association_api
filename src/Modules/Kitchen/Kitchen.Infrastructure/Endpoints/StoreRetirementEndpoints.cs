using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Infrastructure.Seeding;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>
/// KLF (H2): the store retirement runs at boot and only logs a failure, so the settings page reads its state here and can run
/// it again once the cause is fixed. Recorded deviation from the plan: two routes of their own rather than a field on the
/// kitchen warehouses list (the list is also read by line forms, which don't need it).
/// </summary>
internal sealed class StoreRetirementEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder k = app.MapGroup("/api/kitchen/warehouses/store-retirement").WithTags("Kitchen.Production");

        k.MapGet("", async (IKitchenStockPosting stock, CancellationToken ct) => Results.Ok(await StatusAsync(stock, ct)))
            .RequirePermission(KitchenPermissions.Settings.View);

        k.MapPost("/run", async (IServiceProvider services, IKitchenStockPosting stock, CancellationToken ct) =>
            {
                Result run = await KitchenStoreRetirement.RunAsync(services, ct);
                return run.IsFailure ? run.ToProblem() : Results.Ok(await StatusAsync(stock, ct));
            })
            .RequirePermission(KitchenPermissions.Settings.Update);
    }

    private static async Task<StoreRetirementStatus> StatusAsync(IKitchenStockPosting stock, CancellationToken ct)
    {
        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        if (store is null)
        {
            return new StoreRetirementStatus("None", null, null, KitchenStoreRetirement.LastAttemptUtc);
        }

        if (!store.IsActive)
        {
            return new StoreRetirementStatus("Done", null, null, KitchenStoreRetirement.LastAttemptUtc);
        }

        return KitchenStoreRetirement.LastFailure is { } failure
            ? new StoreRetirementStatus("Failed", failure.Code, failure.LocalizedMessage(), KitchenStoreRetirement.LastAttemptUtc)
            : new StoreRetirementStatus("Pending", null, null, KitchenStoreRetirement.LastAttemptUtc);
    }
}
