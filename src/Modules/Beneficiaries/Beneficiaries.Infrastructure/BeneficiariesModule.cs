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

namespace Beneficiaries.Infrastructure;

/// <summary>
/// The module's composition root, mirroring <c>InventoryModule</c>'s exact shape. split-sup-ben
/// Phase 4 added the real <c>Beneficiary</c>/<c>BeneficiaryNeed</c>/lookup features, the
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
        services.AddScoped<IBeneficiaryDirectory, BeneficiaryDirectory>();
        services.AddScoped<Attachments.AttachmentUploadState>(); // BS-A8 (L-A)
        services.AddScoped<IGlobalSearchSource, Discovery.BeneficiarySearchSource>(); // DA-2 (association_web design v2)

        services.AddModuleCqrs<BeneficiariesDbContext>(Assembly.Load("Beneficiaries.Application"));

        services.AddModuleIntegrationEvents<BeneficiariesDbContext>(typeof(BeneficiariesModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(BeneficiariesModule).Assembly);
}
