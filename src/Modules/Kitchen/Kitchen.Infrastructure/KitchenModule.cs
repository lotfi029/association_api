using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Discovery;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Kitchen.Contracts;
using Kitchen.Infrastructure.Access;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kitchen.Infrastructure;

/// <summary>The module's composition root, mirroring <c>BeneficiariesModule</c>'s exact shape.
/// K1 registered the DbContext, the permission source, and CQRS/integration-event scanning; K2
/// adds <c>IKitchenDirectory</c>/<c>IKitchenContext</c>; K4 adds <c>IKitchenRequestReader</c>.</summary>
internal sealed class KitchenModule : IModule
{
    public string Name => "Kitchen";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<KitchenDbContext>(cfg);

        services.AddSingleton<IPermissionSource, KitchenPermissionSource>();

        // Scoped, matching KitchenDbContext's own lifetime - IKitchenContext is a per-request
        // read (mirrors WarehouseContext); IKitchenDirectory is an AsNoTracking read-only view for
        // another module's own write-time checks (mirrors Inventory's ProductDirectory).
        services.AddScoped<IKitchenContext, KitchenContext>();
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyUsageProbe, Beneficiaries.KitchenFamilyUsageProbe>(); // BS-A4
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyRestructureBlockerProbe, Beneficiaries.KitchenFamilyRestructureBlockerProbe>(); // FAM-A4
        services.AddScoped<IKitchenDirectory, KitchenDirectory>();
        services.AddScoped<IKitchenRequestReader, KitchenRequestReader>();
        // DA-2 / DA-3 (association_web design v2): Kitchen's part of the global search and the recent activity feed.
        services.AddScoped<IGlobalSearchSource, Discovery.KitchenSearchSource>();
        services.AddScoped<IRecentActivitySource, Discovery.KitchenActivitySource>();
        services.AddScoped<IKitchenSeasonReader, Seasons.KitchenSeasonReader>();
        services.AddScoped<IKitchenSponsorReader, Seasons.KitchenSponsorReader>(); // RD2 (P5)

        services.AddHostedService<Jobs.PlanEndJob>(); // KV2-K5 (D7)
        services.AddHostedService<Jobs.MealExpiryJob>(); // KV2-K8 (MB-6)

        services.AddModuleCqrs<KitchenDbContext>(Assembly.Load("Kitchen.Application"));

        services.AddModuleIntegrationEvents<KitchenDbContext>(typeof(KitchenModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(KitchenModule).Assembly);
}
