using System.Reflection;
using BuildingBlocks;
using BuildingBlocks.Access;
using BuildingBlocks.Outbox;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts;
using Notifications.Contracts.Days;
using Notifications.Contracts.Waiting;
using Notifications.Infrastructure.Access;
using Notifications.Infrastructure.Check;
using Notifications.Infrastructure.Days;
using Notifications.Infrastructure.Pushing;
using Notifications.Infrastructure.Receivers;

namespace Notifications.Infrastructure;

/// <summary>The notification center (association_docs#292). Every route is the caller's own notifications, except the days for everyone.</summary>
internal sealed class NotificationsModule : IModule
{
    public string Name => "Notifications";

    public IServiceCollection Register(IServiceCollection services, IConfiguration cfg)
    {
        services.AddModuleDbContext<NotificationsDbContext>(cfg);

        services.AddOptions<NotificationOptions>()
            .Bind(cfg.GetSection(NotificationOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<PushOptions>()
            .Bind(cfg.GetSection(PushOptions.SectionName))
            .Validate(o => o.IsWhole, $"{PushOptions.SectionName}: PublicKey, PrivateKey and an https Subject belong together, or none of them.")
            .ValidateOnStart();

        services.AddScoped<INotificationBell, NotificationBell>();
        services.AddSingleton<IPushKey, PushKey>();
        services.AddSingleton<PushSignal>();
        services.AddSingleton<IPushSender, WebPushSender>();
        services.AddSingleton<PushHours>();
        services.AddScoped<MorningNews>();
        services.AddScoped<PushReceiver>();
        services.AddScoped<PushQueue>();
        services.AddScoped<PushSending>();
        services.AddHostedService<PushLoop>();
        services.AddSingleton<IPermissionSource, NotificationsPermissionSource>();
        services.AddScoped<NotificationDays>();
        services.AddScoped<INotificationDays>(sp => sp.GetRequiredService<NotificationDays>());
        services.AddScoped<PeopleReach>();
        services.AddScoped<NotificationCheck>();
        services.AddScoped<DailyDeletion>();
        services.AddSingleton(typeof(IKindRules), Assembly.Load("Notifications.Application").GetType("Notifications.Application.Kinds.KindRules", throwOnError: true)!);
        services.AddHostedService<NotificationLoop>();

        services.AddScoped(Assembly.Load("Notifications.Application").GetType("Notifications.Application.Features.MyNotifications", throwOnError: true)!);
        services.AddWaitingSources(Assembly.Load("Notifications.Application")); // kind 39, which is of every module
        services.AddModuleCqrs<NotificationsDbContext>(Assembly.Load("Notifications.Application"));
        services.AddModuleIntegrationEvents<NotificationsDbContext>(typeof(NotificationsModule).Assembly);

        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapModuleEndpoints(typeof(NotificationsModule).Assembly);
}
