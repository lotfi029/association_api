using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Seeding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Infrastructure;

/// <summary>
/// The module's composition root (N0.4), mirroring <c>HrModule</c>'s exact shape. Ships with no
/// business registrations yet - warehouse scope (N2), the stock engine (N4) and everything after
/// land in their own sessions; N0 only proves the module boots, seeds its 65 permissions, and
/// contributes zero schema.
/// </summary>
internal sealed class InventoryModule : IModule
{
    public string Name => "Inventory";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<InventoryDbContext>(cfg);

        services.AddSingleton<IPermissionSource, InventoryPermissionSource>();

        services.AddModuleCqrs<InventoryDbContext>(Assembly.Load("Inventory.Application"));

        services.AddModuleIntegrationEvents<InventoryDbContext>(typeof(InventoryModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(InventoryModule).Assembly);

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        InventoryDbContext db = services.GetRequiredService<InventoryDbContext>();
        await InventoryLookupSeeder.SeedAsync(db, ct);
    }
}
