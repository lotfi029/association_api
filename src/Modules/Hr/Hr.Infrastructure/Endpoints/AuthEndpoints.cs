using System.Security.Claims;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Hr.Contracts;
using Hr.Contracts.Auth;
using Hr.Domain.Errors;
using Hr.Infrastructure.Authentication;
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

        // /login, /refresh and /logout are the only anonymous routes in this module (no registration
        // endpoint exists - logins are created only through GrantAccess, H12). RV2 (X-M4): login and
        // refresh have separate rate-limit policies, so a burst of logins never starves refresh.
        // SEC-3: the refresh token travels only in the HttpOnly cookie (AuthCookie); the three routes
        // that set or read it refuse a browser request from another origin.
        group.MapPost("/login", async (
            LoginRequest request, HttpContext http,
            ICommandHandler<LoginCommand, AuthTokenResponse> handler, CancellationToken ct) =>
        {
            if (!AuthCookie.OriginAllowed(http))
            {
                return Result.Failure(AuthErrors.OriginNotAllowed).ToProblem();
            }

            Result<AuthTokenResponse> result = await handler.HandleAsync(
                new LoginCommand(request.UserNameOrEmail, request.Password, http.Connection.RemoteIpAddress?.ToString()), ct);
            return result.Match(tokens => Issue(http, tokens), r => r.ToProblem());
        }).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.HrLogin);

        group.MapPost("/refresh", async (
            HttpContext http, ICommandHandler<RefreshTokenCommand, AuthTokenResponse> handler, CancellationToken ct) =>
        {
            if (!AuthCookie.OriginAllowed(http))
            {
                return Result.Failure(AuthErrors.OriginNotAllowed).ToProblem();
            }

            string? raw = AuthCookie.Read(http);
            if (raw is null)
            {
                return Result.Failure(AuthErrors.InvalidRefreshToken).ToProblem();
            }

            Result<AuthTokenResponse> result = await handler.HandleAsync(new RefreshTokenCommand(raw), ct);
            if (result.IsFailure)
            {
                AuthCookie.Delete(http);
                return result.ToProblem();
            }

            return result.Match(tokens => Issue(http, tokens), r => r.ToProblem());
        }).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.HrRefresh);

        // Logout: anonymous on purpose - it must work after the access token expired. It can only
        // end the session of the cookie the browser sent.
        group.MapPost("/logout", async (
            HttpContext http, ICommandHandler<RevokeTokenCommand> handler, CancellationToken ct) =>
        {
            if (!AuthCookie.OriginAllowed(http))
            {
                return Result.Failure(AuthErrors.OriginNotAllowed).ToProblem();
            }

            string? raw = AuthCookie.Read(http);
            AuthCookie.Delete(http);
            if (raw is null)
            {
                return Results.NoContent();
            }

            Result result = await handler.HandleAsync(new RevokeTokenCommand(raw), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.HrAccount);

        // Self-service (FR-ACT-006) - authenticated, no specific permission. EmployeeId is resolved
        // from the caller's OWN claims here, never from the request body, so ChangePasswordCommand
        // can only ever act on the caller's own account.
        group.MapPost("/change-password", async (
            ChangePasswordRequest request, ClaimsPrincipal user,
            ICommandHandler<ChangePasswordCommand> handler, CancellationToken ct) =>
        {
            Guid employeeId = ResolveEmployeeId(user);
            Result result = await handler.HandleAsync(
                new ChangePasswordCommand(employeeId, request.CurrentPassword, request.NewPassword), ct);
            return result.Match(Results.NoContent, r => r.ToProblem());
        }).RequireAuthorization().RequireRateLimiting(RateLimitPolicies.HrAccount);

        // The rules that page states before the first try. No permission: a person who must change their
        // password reads them too (TokenSessionRevalidation lets exactly this GET through). No rate limit:
        // opening the page must not use up HrAccount's change-password and logout attempts.
        group.MapGet("/password-rules", async (
            IQueryHandler<GetPasswordRulesQuery, PasswordRules> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetPasswordRulesQuery(), ct)).Match(Results.Ok, r => r.ToProblem()))
            .RequireAuthorization();
    }

    private static IResult Issue(HttpContext http, AuthTokenResponse tokens)
    {
        AuthCookie.Write(http, tokens.RefreshToken, tokens.RefreshTokenExpiresAt);
        return Results.Ok(new AuthSessionResponse(
            tokens.AccessToken, tokens.AccessTokenExpiresAt, tokens.SessionExpiresAt, tokens.MustChangePassword));
    }

    /// <summary>FIX-9/B6: <c>Guid.TryParse</c>, not <c>Guid.Parse</c> - a malformed or missing
    /// user-id claim throws <see cref="InvalidPrincipalException"/>, matching every other place in
    /// this codebase that resolves the caller's id from claims (<c>EmployeeContext.EmployeeId</c>,
    /// which uses the identical message), rather than letting a <c>NullReferenceException</c>/
    /// <c>FormatException</c> reach <c>GlobalExceptionHandler</c>'s generic 500 fallback.
    /// Unreachable with a token this system itself issues (every token carries a well-formed
    /// <c>NameIdentifier</c> claim) - a consistency fix, not a closed vulnerability.</summary>
    private static Guid ResolveEmployeeId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out Guid id)
            ? id
            : throw new InvalidPrincipalException("The authenticated principal's user id claim is missing or malformed.");

    private sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

    private sealed record LoginRequest(string UserNameOrEmail, string Password);
}
