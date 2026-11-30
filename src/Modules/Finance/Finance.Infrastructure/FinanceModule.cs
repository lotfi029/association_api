using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Discovery;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Finance.Contracts;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Seeding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Finance.Infrastructure;

/// <summary>The Finance module's composition root, the <c>KitchenModule</c> shape plus a <see cref="SeedAsync"/> (Kitchen
/// has none - the seeding hook is <c>InventoryModule</c>'s). The roles (Accountant, FinanceManager) are seeded by Hr's
/// <c>FinanceRoleSeeder</c>, like every other module's roles (Association's D4: Identity is Hr's).</summary>
internal sealed class FinanceModule : IModule
{
    public string Name => "Finance";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<FinanceDbContext>(cfg);

        services.AddSingleton<IPermissionSource, FinancePermissionSource>();

        // D-FIN-19: a per-request read of the caller's fund access rows (the KitchenContext shape).
        services.AddScoped<IFundContext, FundContext>();
        services.AddScoped<global::Finance.Contracts.Funds.IFundDirectory, FundDirectory>(); // SPN
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyUsageProbe, Beneficiaries.FinanceFamilyUsageProbe>(); // BS-A4
        services.AddScoped<global::Beneficiaries.Contracts.IBeneficiaryUsageProbe, Beneficiaries.FinanceBeneficiaryUsageProbe>(); // FAM-A3
        services.AddScoped<global::Suppliers.Contracts.ISupplierUsageProbe, Sponsorships.FinanceSupplierUsageProbe>(); // RVF
        services.AddScoped<global::Beneficiaries.Contracts.INeedLineUsageProbe, Beneficiaries.FinanceNeedLineUsageProbe>(); // RVF (H5)
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyRestructureBlockerProbe, Beneficiaries.FinanceFamilyRestructureBlockerProbe>(); // FAM-A4
        services.AddScoped<global::Beneficiaries.Contracts.IFamilySponsorshipReader, Beneficiaries.FinanceFamilySponsorshipReader>(); // RD2 (P4)
        // DA-2 / DA-3 (association_web design v2): Finance's part of the global search and the recent activity feed.
        services.AddScoped<IGlobalSearchSource, Discovery.FinanceSearchSource>();
        services.AddScoped<IRecentActivitySource, Discovery.FinanceActivitySource>();

        services.AddModuleCqrs<FinanceDbContext>(Assembly.Load("Finance.Application"));

        services.AddModuleIntegrationEvents<FinanceDbContext>(typeof(FinanceModule).Assembly);

        // BS-A5: keeps open-ended sponsorships' rolling schedule 12 months ahead (daily; gated by BackgroundLoops).
        services.AddHostedService<Sponsorships.SponsorshipScheduleJob>();

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(FinanceModule).Assembly);

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        FinanceDbContext db = services.GetRequiredService<FinanceDbContext>();
        await FinanceSeeder.SeedAsync(db, ct);
        TimeProvider clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        ILoggerFactory? loggers = services.GetService<ILoggerFactory>();
        await LoanFundAccountSeeder.SeedAsync(db, clock, loggers?.CreateLogger(typeof(LoanFundAccountSeeder).FullName!) ?? NullLogger.Instance, ct);
        ILogger logger = services.GetService<ILoggerFactory>()?.CreateLogger(typeof(LoanRepackSeeder).FullName!) ?? NullLogger.Instance;
        await LoanRepackSeeder.SeedAsync(db, services.GetService<TimeProvider>() ?? TimeProvider.System, logger, ct);
    }
}
