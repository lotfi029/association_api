using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Settings;
using Kitchen.Infrastructure.Seeding;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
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

        k.MapGet("", async (IKitchenStockPosting stock, KitchenDbContext db, CancellationToken ct) => Results.Ok(await StatusAsync(stock, db, ct)))
            .RequirePermission(KitchenPermissions.Settings.View);

        k.MapPost("/run", async (IServiceProvider services, IKitchenStockPosting stock, KitchenDbContext db, CancellationToken ct) =>
            {
                Result run = await KitchenStoreRetirement.RunAsync(services, ct);
                return run.IsFailure ? run.ToProblem() : Results.Ok(await StatusAsync(stock, db, ct));
            })
            .RequirePermission(KitchenPermissions.Settings.Update);
    }

    /// <summary>KLF-2: the status reads the stored attempt (production settings row), so it survives a restart.</summary>
    private static async Task<StoreRetirementStatus> StatusAsync(IKitchenStockPosting stock, KitchenDbContext db, CancellationToken ct)
    {
        ProductionSetting? row = await db.ProductionSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == ProductionSetting.SingletonId, ct);
        DateTime? at = row?.StoreRetirementAttemptAtUtc;
        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        if (store is null)
        {
            return new StoreRetirementStatus("None", null, null, at);
        }

        if (!store.IsActive)
        {
            return new StoreRetirementStatus("Done", null, null, at);
        }

        return row?.StoreRetirementFailure() is { } failure
            ? new StoreRetirementStatus("Failed", failure.Code, failure.LocalizedMessage(), at)
            : new StoreRetirementStatus("Pending", null, null, at);
    }
}
