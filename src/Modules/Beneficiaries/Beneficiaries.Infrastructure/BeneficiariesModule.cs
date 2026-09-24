using System.Reflection;
using Beneficiaries.Infrastructure.Access;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Beneficiaries.Infrastructure;

/// <summary>
/// split-sup-ben Phase 2. The module's composition root, mirroring <c>InventoryModule</c>'s exact
/// shape. Empty for now - no endpoints, no seed data; Phase 4 adds the real
/// <c>Beneficiary</c>/<c>BeneficiaryNeed</c>/lookup features and the advisory-lock-taking handlers.
/// </summary>
internal sealed class BeneficiariesModule : IModule
{
    public string Name => "Beneficiaries";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<BeneficiariesDbContext>(cfg);

        services.AddSingleton<IPermissionSource, BeneficiariesPermissionSource>();

        services.AddModuleCqrs<BeneficiariesDbContext>(Assembly.Load("Beneficiaries.Application"));

        services.AddModuleIntegrationEvents<BeneficiariesDbContext>(typeof(BeneficiariesModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(BeneficiariesModule).Assembly);
}
