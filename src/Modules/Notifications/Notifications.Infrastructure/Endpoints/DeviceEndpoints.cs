using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Notifications.Contracts;
using Notifications.Domain.Errors;
using Notifications.Infrastructure.Pushing;
using SharedKernel;

namespace Notifications.Infrastructure.Endpoints;

/// <summary>The caller's own notifications on the device they are at (association_docs#306). With no key on the server every call
/// is refused.</summary>
internal sealed class DeviceEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/notifications/devices/{number:guid}").WithTags("Notifications")
            .AddEndpointFilter(async (context, next) => context.HttpContext.RequestServices.GetRequiredService<IPushKey>().PublicKey is null
                ? Result.Failure(NotificationErrors.PushOff).ToProblem()
                : await next(context));

        group.MapPut("/", async (Guid number, RegisterDeviceRequest body, ICommandHandler<RegisterDeviceCommand, DeviceState> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new RegisterDeviceCommand(number, body.Endpoint, body.P256dh, body.Auth), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAuthorization();

        group.MapPut("/on", async (Guid number, TurnDeviceRequest body, ICommandHandler<TurnDeviceCommand> handler, PushSignal pushes, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new TurnDeviceCommand(number, body.IsOn), ct);
            if (result.IsSuccess)
            {
                pushes.Nudge(); // the trial push is saved: it goes at once
            }

            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAuthorization();

        group.MapPut("/paused", async (Guid number, ICommandHandler<PauseDeviceCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new PauseDeviceCommand(number), ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequireAuthorization();
    }

    internal sealed record RegisterDeviceRequest(string? Endpoint, string? P256dh, string? Auth);

    internal sealed record TurnDeviceRequest(bool? IsOn);
}
