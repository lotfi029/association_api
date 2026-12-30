using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts.Days;

namespace Notifications.Contracts.Waiting;

public static class WaitingSourceRegistration
{
    /// <summary>Registers every <see cref="IWaitingSource"/> and <see cref="IKindNumbers"/> of one assembly of the calling module.</summary>
    public static IServiceCollection AddWaitingSources(this IServiceCollection services, Assembly assembly) =>
        services.Scan(scan => scan.FromAssemblies(assembly)
            .AddClasses(classes => classes.AssignableTo<IWaitingSource>(), publicOnly: false)
                .As<IWaitingSource>()
                .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo<IKindNumbers>(), publicOnly: false)
                .As<IKindNumbers>()
                .WithScopedLifetime());
}
