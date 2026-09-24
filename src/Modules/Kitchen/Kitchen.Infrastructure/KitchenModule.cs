using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Kitchen.Infrastructure.Access;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kitchen.Infrastructure;

/// <summary>The module's composition root, mirroring <c>BeneficiariesModule</c>'s exact shape.
/// K1 registers the DbContext, the permission source, and CQRS/integration-event scanning; K2
/// adds <c>IKitchenDirectory</c>/<c>IKitchenContext</c>; K4 adds <c>IKitchenRequestReader</c>.</summary>
internal sealed class KitchenModule : IModule
{
    public string Name => "Kitchen";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<KitchenDbContext>(cfg);

        services.AddSingleton<IPermissionSource, KitchenPermissionSource>();

        services.AddModuleCqrs<KitchenDbContext>(Assembly.Load("Kitchen.Application"));

        services.AddModuleIntegrationEvents<KitchenDbContext>(typeof(KitchenModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(KitchenModule).Assembly);
}
