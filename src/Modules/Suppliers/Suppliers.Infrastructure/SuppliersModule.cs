using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Discovery;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Suppliers.Contracts;
using Suppliers.Infrastructure.Access;

namespace Suppliers.Infrastructure;

/// <summary>
/// The module's composition root, mirroring <c>InventoryModule</c>'s exact shape. split-sup-ben
/// Phase 3 added the real <c>Supplier</c>/<c>SupplierProduct</c> features, endpoints, and the two
/// cross-module read contracts.
/// </summary>
internal sealed class SuppliersModule : IModule
{
    public string Name => "Suppliers";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<SuppliersDbContext>(cfg);

        services.AddSingleton<IPermissionSource, SuppliersPermissionSource>();

        // Scoped, matching SuppliersDbContext's own lifetime - both are AsNoTracking read-only
        // views for another module's own write-time checks (plan §2).
        services.AddScoped<ISupplierDirectory, SupplierDirectory>();
        services.AddScoped<ISupplierCatalogue, SupplierCatalogue>();
        services.AddScoped<IGlobalSearchSource, Discovery.SupplierSearchSource>(); // DA-2 (association_web design v2)

        services.AddModuleCqrs<SuppliersDbContext>(Assembly.Load("Suppliers.Application"));

        services.AddModuleIntegrationEvents<SuppliersDbContext>(typeof(SuppliersModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(SuppliersModule).Assembly);
}
