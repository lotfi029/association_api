using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Notifications.Contracts;
using SharedKernel;

namespace Notifications.Infrastructure.Endpoints;

/// <summary>The caller's own notifications, so any signed-in person may ask: what they may read is decided by what they may act on.</summary>
internal sealed class NotificationEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/notifications").WithTags("Notifications");

        group.MapGet("/", async (
            IQueryHandler<GetNotificationsQuery, NotificationList> handler, HttpContext http, CancellationToken ct,
            bool unread = false, bool waiting = false, string? module = null, int? page = null, int? pageSize = null) =>
        {
            Result<NotificationList> result = await handler.HandleAsync(new GetNotificationsQuery(unread, waiting, module, page, pageSize), ct);
            return result.Match(
                list =>
                {
                    ListResults.WriteTotal(list.Items, http);
                    return Results.Ok(list);
                },
                r => r.ToProblem());
        }).RequireAuthorization();

        group.MapGet("/unread-count", async (IQueryHandler<GetUnreadNotificationsQuery, UnreadNotifications> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetUnreadNotificationsQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAuthorization();

        group.MapGet("/{id:guid}", async (Guid id, IQueryHandler<GetNotificationQuery, NotificationDetail> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetNotificationQuery(id), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAuthorization();

        group.MapPut("/{id:guid}/read", async (Guid id, ICommandHandler<MarkNotificationReadCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new MarkNotificationReadCommand(id), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAuthorization();

        group.MapPut("/read", async (ICommandHandler<MarkAllNotificationsReadCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new MarkAllNotificationsReadCommand(), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAuthorization();
    }
}
