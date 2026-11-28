using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Hr.Infrastructure.Endpoints;

/// <summary>FIX-I4: Settings «سياسة كلمة المرور» - <c>GET|PUT /api/settings/password-policy</c> (Settings.View /
/// Settings.Update) over the <c>Security.Password*</c> rows. The HR-REDESIGN route names (<c>/api/policy/password</c>) and
/// their <c>Identity.PasswordPolicy.*</c> permissions are NOT restored.</summary>
internal sealed class PasswordPolicyEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/settings/password-policy").WithTags("Settings");

        group.MapGet("/", async (IQueryHandler<GetPasswordPolicyQuery, PasswordPolicy> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetPasswordPolicyQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequirePermission(SettingsPermissions.View);

        group.MapPut("/", async (UpdatePasswordPolicyCommand command, ICommandHandler<UpdatePasswordPolicyCommand> handler, CancellationToken ct) =>
            (await handler.HandleAsync(command, ct)).Match(Results.NoContent, r => r.ToProblem()))
            .RequirePermission(SettingsPermissions.Update);
    }
}
