using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Auth;
using Hr.Domain.Enums;
using Hr.Domain.Errors;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharedKernel;

namespace Hr.Application.Features.Auths;

internal sealed class RefreshTokenValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenValidator() => RuleFor(c => c.RefreshToken).NotEmpty();
}

/// <summary>
/// Rotates the presented refresh token. Re-checks lockout/access/employment status (not
/// password - there is none on this path) against FRESH data, the same reasoning Association's
/// own login re-check has: an admin who locks or revokes access between token issuances has
/// performed exactly the intervention this check exists to catch.
/// <para>
/// <b>SEC-1/A3.</b> Also compares <see cref="Domain.Identity.RefreshToken.SecurityStampSnapshot"/>
/// against the employee's CURRENT stamp and rejects a mismatch - without this, a stolen refresh
/// token kept minting 15-minute access tokens for the full remaining
/// refresh token lifetime after the victim changed their password or an admin
/// reset it, because neither wrote to <c>RefreshTokens</c> and this handler compared no stamp.
/// </para>
/// <para>
/// <b>Reuse detection.</b> A refresh token that resolves to an ALREADY-REVOKED row (not merely
/// expired) means either a client retried a stale token, or - the case that matters - a token was
/// stolen and both the thief and the legitimate holder are racing to use it. Since a legitimate
/// client always discards a token the instant it rotates it, presenting an already-revoked one is
/// itself the signal: this revokes every other still-active token for the employee too, not just
/// the presented one, forcing every session to re-authenticate.
/// </para>
/// <para>
/// <b>Why the revoke-chain write goes through a fresh DI scope, not <c>db</c>.</b>
/// <see cref="BuildingBlocks.Behaviors.DomainEventDispatchDecorator{TContext}"/> wraps this whole
/// handler call in one transaction on <c>db</c> and rolls it back on any <c>Result.Failure</c> - the
/// right behaviour for an ordinary business failure, but this branch's write is itself the
/// intended effect of an <c>InvalidRefreshToken</c> failure, not a side effect that should be
/// undone with it. A second, independently-scoped <see cref="HrDbContext"/> (its own connection, no
/// ambient transaction) commits the moment its own <c>SaveChangesAsync</c> returns, so the revoke
/// survives regardless of what the outer decorator does with <c>db</c>'s transaction. Found by hand
/// verification during H3: the first cut wrote through <c>db</c> and the revoke was silently undone
/// every time - the SQL log showed the UPDATE, the row count said one, and the database still had
/// the row unrevoked one query later.
/// </para>
/// <para>
/// <b>FIX-3 (post-review F3): <c>MustChangePassword</c> is reported, deliberately not enforced,
/// here.</b> The admin-reset case is already covered twice over - <c>ResetPassword</c> bumps
/// <c>SecurityStamp</c>, so the stamp-mismatch check above rejects the token, and SEC-1/A3 revokes
/// it outright. The only case left where refresh sees the flag set is a session already mid a
/// forced change (a new account, <c>GrantAccess</c>, or W3's natural password-expiry) - whose
/// access token is already restricted by <see cref="Api.Authentication.TokenSessionRevalidation"/>
/// to exactly one route. Rejecting the refresh there buys no security and only strands a user
/// whose access token expires while they are on the change-password screen. Reported on
/// <see cref="AuthTokenResponse.MustChangePassword"/> instead, so a client stops treating the
/// resulting 401 as an expired-token signal.
/// </para>
/// </summary>
internal sealed class RefreshTokenHandler(
    HrDbContext db,
    UserManager<Employee> userManager,
    IJwtProvider jwtProvider,
    IOptions<AuthSessionOptions> sessionOptions,
    TimeProvider timeProvider,
    IServiceScopeFactory scopeFactory) : ICommandHandler<RefreshTokenCommand, AuthTokenResponse>
{
    public async Task<Result<AuthTokenResponse>> HandleAsync(RefreshTokenCommand command, CancellationToken ct = default)
    {
        string hash = RefreshTokenIssuer.Hash(command.RefreshToken);
        Domain.Identity.RefreshToken? token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        DateTimeOffset now = timeProvider.GetUtcNow();

        if (token is null)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
        }

        if (token.IsRevoked)
        {
            // Reuse of an already-rotated token - revoke every other active token for this
            // employee, through an isolated scope so the write survives this handler's own
            // Result.Failure (see this class's own remarks).
            using IServiceScope scope = scopeFactory.CreateScope();
            HrDbContext isolatedDb = scope.ServiceProvider.GetRequiredService<HrDbContext>();
            List<Domain.Identity.RefreshToken> allActive = await isolatedDb.RefreshTokens
                .Where(t => t.EmployeeId == token.EmployeeId && t.RevokedAt == null)
                .ToListAsync(ct);
            foreach (Domain.Identity.RefreshToken active in allActive)
            {
                active.Revoke(now);
            }

            await isolatedDb.SaveChangesAsync(ct);
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
        }

        // SEC-3: the token's expiry is the earlier of the idle limit and the session's end (one work
        // day) - either way the session is over and the client signs in again.
        if (token.ExpiresAt <= now)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.SessionExpired);
        }

        Employee? employee = await userManager.FindByIdAsync(token.EmployeeId.ToString());
        if (employee is null)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
        }

        // A3: a stolen refresh token must not keep minting access tokens after the victim's
        // password changes or an admin resets it - both bump SecurityStamp (ASP.NET Core
        // Identity's own UpdatePasswordHash does this automatically), so a mismatch here means
        // this token was issued under a since-superseded credential.
        if (!string.Equals(token.SecurityStampSnapshot, employee.SecurityStamp, StringComparison.Ordinal))
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
        }

        if (await userManager.IsLockedOutAsync(employee))
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.AccountLocked);
        }

        if (!employee.HasSystemAccess)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.AccessRevoked);
        }

        if (employee.EmploymentStatus != EmploymentStatus.Active)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.EmployeeInactive);
        }

        IList<string> roles = await userManager.GetRolesAsync(employee);
        (string accessToken, DateTimeOffset accessExpiresAt) = await jwtProvider.GenerateTokenAsync(employee, roles, ct);

        // The rotated token snapshots the freshly-read stamp above, not the presented token's own
        // (necessarily identical, since the mismatch check already passed) - written explicitly
        // rather than copied from `token` so a future reader never has to wonder which one it is.
        // SEC-3: the rotated token stays in the same session, so it never outlives the sign-in's day.
        (string rawRefreshToken, Domain.Identity.RefreshToken newToken) = RefreshTokenIssuer.Issue(
            employee.Id, now, sessionOptions.Value, employee.SecurityStamp ?? string.Empty,
            token.SessionId, token.SessionStartedAt);
        db.RefreshTokens.Add(newToken);
        token.Revoke(now, newToken.Id);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // INV-FIX-7/R9: two concurrent refreshes presenting the SAME still-valid token both
            // read it un-revoked, and both try to revoke it and mint their own rotated token - the
            // xmin concurrency token (FIX-2) catches the loser here. The loser must not surface as
            // a bare 409/500: the client's own refresh interceptor treats 401 as "sign in again",
            // the correct action for a token that just lost a race to rotate (its own presented
            // token is now revoked by the winner, so it genuinely is invalid from here on).
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
        }

        return Result.Success(new AuthTokenResponse(
            accessToken, accessExpiresAt, rawRefreshToken, newToken.ExpiresAt,
            RefreshTokenIssuer.SessionEnd(token.SessionStartedAt, sessionOptions.Value), employee.MustChangePassword));
    }
}
