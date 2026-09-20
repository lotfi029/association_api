using System.Security.Claims;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Hr.Infrastructure.Endpoints;

internal sealed class AuthEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/auth").WithTags("Auth");

        // /login and /refresh are the only anonymous routes in this module (no registration
        // endpoint exists - logins are created only through GrantAccess, H12). Both share the
        // HrAuth rate-limit policy - a script hammering either costs the same throttle.
        group.MapPost("/login", async (
            LoginCommand command, ICommandHandler<LoginCommand, AuthTokenResponse> handler, CancellationToken ct) =>
        {
            Result<AuthTokenResponse> result = await handler.HandleAsync(command, ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.HrAuth);

        group.MapPost("/refresh", async (
            RefreshTokenCommand command, ICommandHandler<RefreshTokenCommand, AuthTokenResponse> handler, CancellationToken ct) =>
        {
            Result<AuthTokenResponse> result = await handler.HandleAsync(command, ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.HrAuth);

        // Self-service (FR-ACT-006/logout) - authenticated, no specific permission. EmployeeId
        // is resolved from the caller's OWN claims here, never from the request body, so
        // ChangePasswordCommand/RevokeTokenCommand can only ever act on the caller's own account.
        group.MapPost("/change-password", async (
            ChangePasswordRequest request, ClaimsPrincipal user,
            ICommandHandler<ChangePasswordCommand> handler, CancellationToken ct) =>
        {
            Guid employeeId = ResolveEmployeeId(user);
            Result result = await handler.HandleAsync(
                new ChangePasswordCommand(employeeId, request.CurrentPassword, request.NewPassword), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAuthorization().RequireRateLimiting(RateLimitPolicies.HrAuth);

        group.MapPost("/revoke", async (
            RevokeTokenRequest request, ClaimsPrincipal user,
            ICommandHandler<RevokeTokenCommand> handler, CancellationToken ct) =>
        {
            Guid employeeId = ResolveEmployeeId(user);
            Result result = await handler.HandleAsync(new RevokeTokenCommand(employeeId, request.RefreshToken), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAuthorization().RequireRateLimiting(RateLimitPolicies.HrAuth);
    }

    private static Guid ResolveEmployeeId(ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

    private sealed record RevokeTokenRequest(string RefreshToken);
}
