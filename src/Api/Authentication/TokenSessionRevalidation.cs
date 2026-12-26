using System.Security.Claims;
using Hr.Contracts;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;

namespace Api.Authentication;

/// <summary>
/// SEC-1/A2 (per-request security-stamp revalidation) and A4 (MustChangePassword route
/// restriction), wired as <see cref="JwtBearerEvents.OnTokenValidated"/>/
/// <see cref="JwtBearerEvents.OnChallenge"/> in <c>DI.cs</c>.
/// <para>
/// <b>One indexed database read per authenticated request, accepted deliberately, not cached.</b>
/// Caching the stamp would reintroduce a smaller version of the exact defect this fix closes -
/// the review's own finding was that H12's whole stamp-invalidation mechanism bumped a value
/// nothing on the request path read, so a revoked user kept full access for up to
/// <c>ExpiryMinutes</c>. <c>Employee.RevokeAccess</c>'s own doc comment already commits to "live
/// sessions invalidated within 60 s"; a cache would spend that budget for nothing. Every
/// authenticated route already opens a scoped <c>HrDbContext</c> and queries through it - one more
/// indexed primary-key lookup on an already-open pooled connection is not the bottleneck.
/// <c>ITokenSessionValidator</c>/<c>EffectivePermissionService</c> both already recompute on every
/// call with no cache; this follows the same shape.
/// </para>
/// <para>
/// <b>R3: a database blip must not become a mass forced logout.</b> If the revalidation read
/// itself throws (a transient Postgres error, a pool exhaustion, a timeout), failing every request
/// with <c>401</c> would make every client immediately discard its still-valid token and race to
/// re-authenticate against a database that is already struggling - a login storm caused by the
/// very check meant to harden the system. <see cref="TokenSessionUnavailableException"/> is kept
/// distinct from <see cref="TokenRevalidationFailedException"/> for exactly this reason:
/// <see cref="OnChallengeAsync"/> maps it to <c>503</c>, which a well-behaved client retries,
/// rather than <c>401</c>, which a well-behaved client re-authenticates against.
/// </para>
/// </summary>
internal static class TokenSessionRevalidation
{
    public static async Task OnTokenValidatedAsync(TokenValidatedContext context)
    {
        // NOT JwtRegisteredClaimNames.Sub - AddJwtBearer's default MapInboundClaims=true has
        // already renamed "sub" to ClaimTypes.NameIdentifier by the time this handler runs (the
        // same remapping JwtProvider.ValidateToken's own doc comment and HttpCurrentUser both
        // already account for). Reading "sub" here found nothing and failed every request with
        // "invalid_subject" until caught by hand-verification against a real token - a reminder
        // that this project's own build proves the code compiles, not that it authenticates.
        string? subject = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (subject is null || !Guid.TryParse(subject, out Guid employeeId))
        {
            context.Fail(new TokenRevalidationFailedException("invalid_subject"));
            return;
        }

        ITokenSessionValidator validator = context.HttpContext.RequestServices.GetRequiredService<ITokenSessionValidator>();

        TokenSessionState? state;
        try
        {
            state = await validator.GetAsync(employeeId, context.HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Api.Authentication.TokenSessionRevalidation")
                .LogError(ex, "Token session revalidation failed for employee {EmployeeId}", employeeId);
            context.Fail(new TokenSessionUnavailableException(ex));
            return;
        }

        if (state is null)
        {
            context.Fail(new TokenRevalidationFailedException("user_not_found"));
            return;
        }

        string? tokenStamp = context.Principal?.FindFirstValue(TokenClaims.SecurityStamp);
        if (!string.Equals(tokenStamp, state.SecurityStamp, StringComparison.Ordinal))
        {
            context.Fail(new TokenRevalidationFailedException("stamp_mismatch"));
            return;
        }

        // A4: the LIVE flag, not the token's own must_change_password claim - the claim can only
        // ever be as fresh as the token's own issuance, but this handler already re-read the
        // employee row for the stamp check above, so using the live value costs nothing extra and
        // is strictly more correct (an admin-issued reset takes effect on the very next request,
        // not the next login).
        if (state.MustChangePassword && !IsOpenWhileChangeIsForced(context.HttpContext.Request))
        {
            context.Fail(new TokenRevalidationFailedException("must_change_password"));
        }
    }

    public static async Task OnChallengeAsync(JwtBearerChallengeContext context)
    {
        if (context.AuthenticateFailure is TokenSessionUnavailableException)
        {
            context.HandleResponse();
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers.Append(
                "WWW-Authenticate",
                "Bearer error=\"temporarily_unavailable\", error_description=\"token session validation is temporarily unavailable\"");
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service Unavailable",
                Detail = "Token validation is temporarily unavailable. Retry shortly.",
                Type = "https://tools.ietf.org/html/rfc7231#section-6.6.4",
            });
            return;
        }

        if (context.AuthenticateFailure is TokenRevalidationFailedException revalidationFailure)
        {
            context.HandleResponse();
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.Append(
                "WWW-Authenticate",
                $"Bearer error=\"invalid_token\", error_description=\"{revalidationFailure.Message}\"");
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = revalidationFailure.Message,
                Type = "https://tools.ietf.org/html/rfc7235#section-3.1",
            });
            return;
        }

        // Anything else (no token presented, an expired-lifetime token, a bad signature, a wrong
        // issuer/audience) is the framework's own concern - leave its default challenge behaviour
        // untouched rather than risk echoing a raw framework exception message back to the client.
    }

    /// <summary>A4's carve-outs: a MustChangePassword-restricted token may reach exactly these two
    /// routes - the change itself, and the rules the new password must meet. Method and full path
    /// must both match, never a prefix. Matched on the raw request path - authentication runs
    /// before endpoint routing has resolved anything else usable here.</summary>
    private static bool IsOpenWhileChangeIsForced(HttpRequest request) =>
        HttpMethods.IsPost(request.Method)
            && request.Path.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase)
        || HttpMethods.IsGet(request.Method)
            && request.Path.Equals("/api/auth/password-rules", StringComparison.OrdinalIgnoreCase);
}
