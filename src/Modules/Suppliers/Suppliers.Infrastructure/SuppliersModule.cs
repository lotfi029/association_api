using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Suppliers.Infrastructure.Access;

namespace Suppliers.Infrastructure;

/// <summary>
/// split-sup-ben Phase 2. The module's composition root, mirroring <c>InventoryModule</c>'s exact
/// shape. Empty for now - no endpoints, no seed data, no jobs; Phase 3 adds the real
/// <c>Supplier</c>/<c>SupplierProduct</c> features.
/// </summary>
internal sealed class SuppliersModule : IModule
{
    public string Name => "Suppliers";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<SuppliersDbContext>(cfg);

        services.AddSingleton<IPermissionSource, SuppliersPermissionSource>();

        services.AddModuleCqrs<SuppliersDbContext>(Assembly.Load("Suppliers.Application"));

        services.AddModuleIntegrationEvents<SuppliersDbContext>(typeof(SuppliersModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(SuppliersModule).Assembly);
}
