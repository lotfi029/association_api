using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Notifications.Contracts.Waiting;

public static class WaitingSourceRegistration
{
    /// <summary>Registers every <see cref="IWaitingSource"/> of one assembly of the calling module.</summary>
    public static IServiceCollection AddWaitingSources(this IServiceCollection services, Assembly assembly) =>
        services.Scan(scan => scan.FromAssemblies(assembly)
            .AddClasses(classes => classes.AssignableTo<IWaitingSource>(), publicOnly: false)
                .As<IWaitingSource>()
                .WithScopedLifetime());
}
