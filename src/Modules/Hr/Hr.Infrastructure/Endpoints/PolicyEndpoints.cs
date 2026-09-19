using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

/// <summary>
/// H7 - 2 operations, not the plan's placeholder 4. Association declares
/// <c>HR.AccessConfig.View</c>/<c>.Update</c> (this repo's <c>Identity.AccessPolicy.*</c>, H1's
/// rename) in its permission registry but never gates a real command/query handler with either -
/// confirmed by grep across the whole source tree before writing this endpoint, not assumed. The
/// only real Policy feature in the source is password policy (Get + Update); this port builds
/// exactly that, leaving the two `AccessPolicy` permission constants declared-but-unused, matching
/// the source's own actual state rather than inventing a feature to consume them. Recorded in
/// PROGRESS.md's H7 entry, same pattern as H4/H5's own plan-count corrections.
/// </summary>
internal sealed class PolicyEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder policy = app.MapGroup("/api/policy/password").WithTags("Policy");

        policy.MapGet("/", async (
            IQueryHandler<GetPasswordPolicyQuery, PasswordPolicySettings> handler, CancellationToken ct) =>
        {
            Result<PasswordPolicySettings> result = await handler.HandleAsync(new GetPasswordPolicyQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(IdentityPermissions.PasswordPolicy.View);

        policy.MapPut("/", async (
            PasswordPolicySettings settings, ICommandHandler<UpdatePasswordPolicyCommand> handler, CancellationToken ct) =>
        {
            Result result = await handler.HandleAsync(new UpdatePasswordPolicyCommand(settings), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequirePermission(IdentityPermissions.PasswordPolicy.Update);
    }
}
