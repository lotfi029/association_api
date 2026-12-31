using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Notifications.Contracts;

namespace Hr.Infrastructure.Endpoints;

/// <summary><c>GET|PUT /api/settings/exception-notice</c> (association_docs#296). It is an HR setting, changed only in «المواعيد للجميع»,
/// so it is gated like that tab. <c>Settings.*</c> stays the letterhead and the password policy only.</summary>
internal sealed class ExceptionNoticeEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/settings/exception-notice").WithTags("Settings");

        group.MapGet("/", async (IQueryHandler<GetExceptionNoticeQuery, ExceptionNotice> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetExceptionNoticeQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(NotificationsPermissions.Settings.Manage);

        group.MapPut("/", async (UpdateExceptionNoticeCommand command, ICommandHandler<UpdateExceptionNoticeCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(NotificationsPermissions.Settings.Manage);
    }
}
