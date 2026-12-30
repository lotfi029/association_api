using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Notifications.Contracts;

namespace Notifications.Infrastructure.Endpoints;

/// <summary>«إعدادات الإشعارات» (association_docs#296): each person's own kinds, and the days for everyone.</summary>
internal sealed class NotificationSettingsEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder kinds = app.MapGroup("/api/notifications/kinds").WithTags("Notifications");

        kinds.MapGet("/", async (IQueryHandler<GetMyNotificationKindsQuery, IReadOnlyList<MyNotificationKind>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetMyNotificationKindsQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAuthorization();

        kinds.MapPut("/{kind:int}", async (int kind, TurnKindRequest body, ICommandHandler<TurnNotificationKindCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new TurnNotificationKindCommand(kind, body.IsOn), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAuthorization();

        RouteGroupBuilder days = app.MapGroup("/api/notifications/days").WithTags("Notifications");

        days.MapGet("/", async (IQueryHandler<GetNotificationDaysQuery, IReadOnlyList<NotificationKindDays>> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetNotificationDaysQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(NotificationsPermissions.Settings.Manage);

        days.MapPut("/{kind:int}", async (int kind, SetDaysRequest body, ICommandHandler<SetNotificationDaysCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new SetNotificationDaysCommand(kind, body.Days), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(NotificationsPermissions.Settings.Manage);
    }

    internal sealed record TurnKindRequest(bool? IsOn);

    internal sealed record SetDaysRequest(int Days);
}
