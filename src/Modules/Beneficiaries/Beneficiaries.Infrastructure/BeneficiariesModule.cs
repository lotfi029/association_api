using System.Reflection;
using Beneficiaries.Contracts;
using Beneficiaries.Infrastructure.Access;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Discovery;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts.Waiting;

namespace Beneficiaries.Infrastructure;

/// <summary>
/// The module's composition root, mirroring <c>InventoryModule</c>'s exact shape. split-sup-ben
/// Phase 4 added the real <c>Family</c>/<c>FamilyNeed</c>/lookup features, the
/// advisory-lock-taking handlers, and the two cross-module read contracts.
/// </summary>
internal sealed class BeneficiariesModule : IModule
{
    public string Name => "Beneficiaries";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<BeneficiariesDbContext>(cfg);

        services.AddSingleton<IPermissionSource, BeneficiariesPermissionSource>();

        // Scoped, matching BeneficiariesDbContext's own lifetime - both are AsNoTracking
        // read-only views for another module's own write-time checks (plan §2).
        services.AddScoped<IFamilyDirectory, FamilyDirectory>();
        services.AddScoped<IMemberDepartureReader, MemberDepartureReader>(); // association_docs#297: who died or left with lent devices
        services.AddScoped<Needs.NeedSources>(); // NWF: the reads a need's create and edit check against
        services.AddScoped<global::Beneficiaries.Contracts.Needs.INeedDirectory, Needs.NeedDirectory>(); // NWF
        services.AddScoped<IFamilyUsageProbe, Spn.SpnFamilyUsageProbe>(); // SPN: the engine's rows naming a family
        services.AddScoped<IFamilyAidReader, Spn.SpnFamilyAidReader>();
        services.AddScoped<IBeneficiaryUsageProbe, Spn.SpnPersonUsageProbe>();
        services.AddScoped<IFamilyRestructureBlockerProbe, Spn.SpnRestructureBlockerProbe>();
        services.AddScoped<IFamilySponsorshipReader, Spn.SpnFamilySponsorshipReader>();
        services.AddScoped<ISponsorOrderLineDirectory, Spn.SpnOrderLineDirectory>(); // a family's money in Finance: the health rule
        services.AddScoped<Suppliers.Contracts.ISupplierUsageProbe, Spn.SpnSupplierUsageProbe>();
        services.AddScoped<Attachments.AttachmentUploadState>(); // BS-A8 (L-A)
        services.AddScoped<IGlobalSearchSource, Discovery.FamilySearchSource>(); // DA-2 (association_web design v2)

        services.AddModuleCqrs<BeneficiariesDbContext>(Assembly.Load("Beneficiaries.Application"));
        services.AddWaitingSources(Assembly.Load("Beneficiaries.Application")); // association_docs#292: what waits here, for the notifications

        // FIX-I3: this module's rows in the global audit log (renames + the Health redaction) - Application's
        // AuditEntityNames, so registered by type name (the D-8 shape).
        services.AddScoped(
            typeof(BuildingBlocks.Auditing.IAuditRedactor),
            Assembly.Load("Beneficiaries.Application").GetType("Beneficiaries.Application.Features.FamilyAuditRedactor", throwOnError: true)!);

        // «ما تنتظره الآن» and «آخر مساعدة»: lives in Application, registered by type name (the D-8 shape).
        services.AddScoped(Assembly.Load("Beneficiaries.Application").GetType("Beneficiaries.Application.Features.FamilyNow", throwOnError: true)!);

        services.AddModuleIntegrationEvents<BeneficiariesDbContext>(typeof(BeneficiariesModule).Assembly);
        // LR: the lending timeline handlers live in Application.
        services.AddModuleIntegrationEvents<BeneficiariesDbContext>(Assembly.Load("Beneficiaries.Application"));

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(BeneficiariesModule).Assembly);
}
