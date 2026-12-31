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
using Notifications.Contracts.Waiting;

namespace Kitchen.Infrastructure;

/// <summary>The module's composition root, mirroring <c>BeneficiariesModule</c>'s exact shape.
/// K1 registered the DbContext, the permission source, and CQRS/integration-event scanning; K2
/// adds <c>IKitchenDirectory</c>. REVIEW-2026-12 removed <c>IKitchenContext</c> (KST left it answering every kitchen).</summary>
internal sealed class KitchenModule : IModule
{
    public string Name => "Kitchen";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<KitchenDbContext>(cfg);

        services.AddSingleton<IPermissionSource, KitchenPermissionSource>();

        services.AddScoped<global::Beneficiaries.Contracts.IFamilyUsageProbe, Beneficiaries.KitchenFamilyUsageProbe>(); // BS-A4
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyAidReader, Beneficiaries.KitchenFamilyAidReader>();
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyRestructureBlockerProbe, Beneficiaries.KitchenFamilyRestructureBlockerProbe>(); // FAM-A4
        services.AddScoped<global::Suppliers.Contracts.ISupplierUsageProbe, Distributions.KitchenSupplierUsageProbe>(); // MSP
        // DA-2 / DA-3 (association_web design v2): Kitchen's part of the global search and the recent activity feed.
        services.AddScoped<IGlobalSearchSource, Discovery.KitchenSearchSource>();
        services.AddScoped<IRecentActivitySource, Discovery.KitchenActivitySource>();
        services.AddScoped<IKitchenSponsorReader, KitchenSponsorReader>(); // RD2 (P5)
        services.AddScoped<IKitchenWarehouseReader, KitchenWarehouseReader>(); // KLF (M6)

        services.AddHostedService<Jobs.MealExpiryJob>(); // KV2-K8 (MB-6)

        services.AddModuleCqrs<KitchenDbContext>(Assembly.Load("Kitchen.Application"));
        services.AddWaitingSources(Assembly.Load("Kitchen.Application")); // association_docs#292: what waits here, for the notifications

        services.AddModuleIntegrationEvents<KitchenDbContext>(typeof(KitchenModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(KitchenModule).Assembly);

    /// <summary>KL-A6 (Q12): retires the hidden kitchen store once (its stock, open purchase orders and active flag).</summary>
    public Task SeedAsync(IServiceProvider services, CancellationToken ct = default) =>
        Seeding.KitchenStoreRetirement.RunAsync(services, ct);
}
