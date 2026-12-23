using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Discovery;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Inventory.Contracts;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Jobs;
using Inventory.Infrastructure.Seeding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Infrastructure;

/// <summary>
/// The module's composition root (N0.4), mirroring <c>HrModule</c>'s exact shape.
/// </summary>
internal sealed class InventoryModule : IModule
{
    public string Name => "Inventory";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<InventoryDbContext>(cfg);

        services.AddSingleton<IPermissionSource, InventoryPermissionSource>();

        // N2: the warehouse-scope seam, scoped (per-request) matching IEmployeeContext's own
        // lifetime.
        services.AddScoped<IWarehouseContext, WarehouseContext>();
        services.AddScoped<global::Suppliers.Contracts.ISupplierUsageProbe, Purchasing.PurchaseOrderSupplierUsageProbe>(); // PNK D13
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyUsageProbe, Beneficiaries.InventoryFamilyUsageProbe>();
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyAidReader, Beneficiaries.InventoryFamilyAidReader>();
        services.AddScoped<global::Beneficiaries.Contracts.IBeneficiaryUsageProbe, Beneficiaries.InventoryPersonUsageProbe>(); // LR (R1)
        services.AddScoped<Contracts.Lending.ILendingDirectory, Lendings.LendingDirectory>(); // LR (plan §7.1) // BS-A4
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyRestructureBlockerProbe, Beneficiaries.InventoryFamilyRestructureBlockerProbe>(); // FAM-A4
        services.AddScoped<global::Beneficiaries.Contracts.Needs.INeedUsageProbe, Beneficiaries.InventoryNeedUsageProbe>(); // NWF N2
        services.AddScoped<Contracts.Needs.INeedSupplyReader, Needs.NeedSupplyReader>(); // NWF N2

        // split-sup-ben Phase 3, plan §2: a read-only view of Products for another module's own
        // write-time existence checks (Suppliers' LinkSupplierProductHandler; Kitchen's readers).
        services.AddScoped<IProductDirectory, ProductDirectory>();

        // B1 (G1): a read-only, whole-catalogue view of warehouses for Kitchen's own reference
        // lookup - registered right after IProductDirectory, matching that registration's own
        // reasoning.
        services.AddScoped<IWarehouseDirectory, WarehouseDirectory>();
        services.AddScoped<IStockAvailabilityReader, StockAvailabilityReader>(); // SE-2 (program due list)
        services.AddScoped<IFamilyIssueReader, Beneficiaries.FamilyIssueReader>();
        services.AddScoped<IProgramIssueReader, ProgramIssueReader>(); // SE-3 (program order issues)

        // KS-A2 (P5/P14): the kitchen reads store availability and purchase-order numbers through these.
        services.AddScoped<IGoodsContributionReader, Reports.GoodsContributionReader>(); // INV3 P5
        services.AddScoped<IKitchenExtraSettingsReader, Settings.KitchenExtraSettingsReader>();
        services.AddScoped<IPurchaseOrderDirectory, PurchaseOrderDirectory>();
        services.AddScoped<IUnitCostEstimator, Costing.UnitCostEstimator>();
        // DA-2 / DA-3 (association_web design v2): Inventory's part of the global search and the recent activity feed.
        services.AddScoped<IGlobalSearchSource, Discovery.InventorySearchSource>();
        services.AddScoped<IRecentActivitySource, Discovery.InventoryActivitySource>();

        services.AddModuleCqrs<InventoryDbContext>(Assembly.Load("Inventory.Application"));

        // KV2 ADR-KV2-1 (D-8): the one synchronous kitchen contract. It lives in Application (beside DocumentPosting) and is
        // registered here by type name, the AddModuleCqrs precedent.
        services.AddScoped(typeof(Contracts.Kitchen.IKitchenStockPosting),
            Assembly.Load("Inventory.Application").GetType("Inventory.Application.Features.KitchenStock.KitchenStockPosting", throwOnError: true)!);

        services.AddModuleIntegrationEvents<InventoryDbContext>(typeof(InventoryModule).Assembly);

        // N9: FR §18's own two jobs, gated by BackgroundLoops.Enabled like HR's
        // RefreshTokenPruningService.
        services.AddHostedService<LowStockJob>();

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(InventoryModule).Assembly);

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        InventoryDbContext db = services.GetRequiredService<InventoryDbContext>();
        await InventorySettingsSeeder.SeedAsync(db, ct);
        await WarehouseFundSeeder.SeedAsync(db, services.GetRequiredService<Finance.Contracts.Funds.IFundDirectory>(), ct);
    }
}
