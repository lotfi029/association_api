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
using Notifications.Contracts.Receivers;
using Notifications.Contracts.Waiting;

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
        services.AddScoped<IFundReach, FundReach>(); // association_docs#302: the same rule for any employee, for the notifications
        services.AddScoped<global::Finance.Contracts.Funds.IFundDirectory, FundDirectory>(); // SPN
        services.AddScoped<global::Finance.Contracts.Funds.IKitchenFundReader, KitchenFundReader>(); // KD-6
        services.AddScoped<global::Finance.Contracts.Funds.IAccountDirectory, AccountDirectory>(); // NWF
        services.AddScoped<global::Finance.Contracts.Funds.IExpenseCategoryDirectory, ExpenseCategoryDirectory>(); // NWF
        services.AddScoped<global::Finance.Contracts.Parties.ISponsorshipMoneyReader, Parties.SponsorshipMoneyReader>();
        services.AddScoped<global::Finance.Contracts.Funds.IPurchaseOrderMoneyReader, PurchaseOrderMoneyReader>(); // PO-6S
        services.AddScoped<global::Finance.Contracts.Funds.IFundCheckReader, FundCheckReader>(); // association_docs#138
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyUsageProbe, Beneficiaries.FinanceFamilyUsageProbe>(); // BS-A4
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyAidReader, Beneficiaries.FinanceFamilyAidReader>();
        services.AddScoped<global::Beneficiaries.Contracts.Needs.INeedUsageProbe, Beneficiaries.FinanceNeedUsageProbe>(); // NWF N3
        services.AddScoped<Contracts.Needs.INeedExpenseReader, Needs.NeedExpenseReader>(); // NWF N3
        services.AddScoped<global::Suppliers.Contracts.ISupplierUsageProbe, Parties.FinanceSupplierUsageProbe>();
        services.AddScoped<global::Beneficiaries.Contracts.IFamilyRestructureBlockerProbe, Beneficiaries.FinanceFamilyRestructureBlockerProbe>(); // FAM-A4
        // DA-2 / DA-3 (association_web design v2): Finance's part of the global search and the recent activity feed.
        services.AddScoped<IGlobalSearchSource, Discovery.FinanceSearchSource>();
        services.AddScoped<IRecentActivitySource, Discovery.FinanceActivitySource>();

        services.AddModuleCqrs<FinanceDbContext>(Assembly.Load("Finance.Application"));
        services.AddWaitingSources(Assembly.Load("Finance.Application")); // association_docs#292: what waits here, for the notifications

        // PTY phase 3 (decision 14): the second written synchronous contract after ADR-KV2-1 - SPN posts its own money
        // document at once when the caller holds Finance.Transactions.Submit.
        services.AddScoped(typeof(global::Finance.Contracts.Parties.ISponsorshipPosting),
            Assembly.Load("Finance.Application").GetType("Finance.Application.Features.Parties.SponsorshipPosting", throwOnError: true)!);

        services.AddModuleIntegrationEvents<FinanceDbContext>(typeof(FinanceModule).Assembly);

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
        await LoanWriteOffCopy.RunAsync(db, loggers?.CreateLogger(typeof(LoanWriteOffCopy).FullName!) ?? NullLogger.Instance, ct);
        await TransactionFamilyFill.RunAsync(db, loggers?.CreateLogger(typeof(TransactionFamilyFill).FullName!) ?? NullLogger.Instance, ct);
        await TransactionSourceFill.RunAsync(db, loggers?.CreateLogger(typeof(TransactionSourceFill).FullName!) ?? NullLogger.Instance, ct);
    }
}
