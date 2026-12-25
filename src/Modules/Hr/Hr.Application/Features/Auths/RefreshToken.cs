using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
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
/// <b>Lost answer.</b> A browser that never received the answer sends the replaced token again. For
/// <see cref="AuthSessionOptions.RefreshRetrySeconds"/>, and only while the replacement is unused,
/// that gets a new sibling token in the same session. The old token and its replacement are not
/// written, so the window never restarts; the first sibling to be used revokes the others.
/// </para>
/// <para>
/// <b>Reuse detection.</b> Any other ALREADY-REVOKED token (not merely expired) is treated as
/// stolen: this revokes every still-active token for the employee, forcing every session to
/// re-authenticate. The exception is a token that was still active when this request arrived and was
/// revoked while it waited for the lock: it lost a race, so it is refused and nothing else is
/// revoked. A sibling dropped because another one was used is reuse even then.
/// </para>
/// <para>
/// <b>Accepted cost.</b> Someone who replays a stolen token once inside the window and then stops
/// leaves no alarm and holds one 15-minute access token.
/// </para>
/// <para>
/// <b>One at a time.</b> Refresh and logout take <see cref="RefreshTokenLock"/> for the employee
/// before the first tracked read. Password change, reset and access revocation do not, so the
/// concurrency catches stay.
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
    private const int ReuseRevokeAttempts = 3;

    public async Task<Result<AuthTokenResponse>> HandleAsync(RefreshTokenCommand command, CancellationToken ct = default)
    {
        string hash = RefreshTokenIssuer.Hash(command.RefreshToken);
        var presented = await db.RefreshTokens
            .Where(t => t.TokenHash == hash)
            .Select(t => new { t.EmployeeId, WasActive = t.RevokedAt == null })
            .FirstOrDefaultAsync(ct);
        if (presented is null)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
        }

        await AdvisoryLock.AcquireXactAsync(db, [RefreshTokenLock.KeyFor(presented.EmployeeId)], ct);

        // Both after the lock: the wait must count against the window, and an earlier tracked read
        // would hide what the previous holder wrote.
        DateTimeOffset now = timeProvider.GetUtcNow();
        Domain.Identity.RefreshToken? token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null)
        {
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
        }

        DateTimeOffset expiresAt = token.ExpiresAt;
        if (token.IsRevoked)
        {
            DateTimeOffset? unusedReplacementExpiresAt = await FindUnusedReplacementExpiryAsync(token, now, ct);
            if (unusedReplacementExpiresAt is null)
            {
                if (!presented.WasActive || await IsDroppedSiblingAsync(token, ct))
                {
                    await RevokeAllActiveAsync(token.EmployeeId, now);
                }

                return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
            }

            // A retry lives as long as the token whose answer was lost.
            expiresAt = unusedReplacementExpiresAt.Value;
        }

        // SEC-3: the token's expiry is the earlier of the idle limit and the session's end (one work
        // day) - either way the session is over and the client signs in again.
        if (expiresAt <= now)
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

        // A retry only adds a sibling. A first use replaces the token and drops its unused siblings.
        if (!token.IsRevoked)
        {
            List<Domain.Identity.RefreshToken> siblings = await db.RefreshTokens
                .Where(t => t.SessionId == token.SessionId && t.Id != token.Id && t.RevokedAt == null)
                .ToListAsync(ct);
            foreach (Domain.Identity.RefreshToken sibling in siblings)
            {
                sibling.Revoke(now);
            }

            token.Revoke(now, newToken.Id);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // INV-FIX-7/R9: a password change, reset or access revocation (they do not take the
            // employee lock) revoked one of these rows after it was read - the xmin concurrency
            // token (FIX-2) catches it here. It must not surface as a bare 409/500: the client's own
            // refresh interceptor treats 401 as "sign in again", the correct action for a token that
            // is now revoked.
            return Result.Failure<AuthTokenResponse>(AuthErrors.InvalidRefreshToken);
        }

        return Result.Success(new AuthTokenResponse(
            accessToken, accessExpiresAt, rawRefreshToken, newToken.ExpiresAt,
            RefreshTokenIssuer.SessionEnd(token.SessionStartedAt, sessionOptions.Value), employee.MustChangePassword));
    }

    /// <summary>The expiry of the token that replaced <paramref name="token"/> when presenting it again
    /// is a retry (inside the window, replacement never used), otherwise null.</summary>
    private async Task<DateTimeOffset?> FindUnusedReplacementExpiryAsync(
        Domain.Identity.RefreshToken token, DateTimeOffset now, CancellationToken ct)
    {
        if (!token.CanBeRetried(now, TimeSpan.FromSeconds(sessionOptions.Value.RefreshRetrySeconds)))
        {
            return null;
        }

        return await db.RefreshTokens
            .Where(t => t.Id == token.ReplacedByTokenId && t.RevokedAt == null)
            .Select(t => (DateTimeOffset?)t.ExpiresAt)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Revoked with no replacement while its session goes on: another sibling was used. A logout
    /// or a password change leaves nothing active in the session.</summary>
    private async Task<bool> IsDroppedSiblingAsync(Domain.Identity.RefreshToken token, CancellationToken ct) =>
        token.ReplacedByTokenId is null
        && await db.RefreshTokens.AnyAsync(t => t.SessionId == token.SessionId && t.RevokedAt == null, ct);

    /// <summary>Reuse: revokes every active token of the employee through an isolated scope, so the write
    /// survives this handler's own <c>Result.Failure</c> (see this class's own remarks). It takes no
    /// CancellationToken on purpose - a caller that disconnects must not cancel it. The last failed
    /// attempt throws: a revocation that did not happen must not look like one that did.</summary>
    private async Task RevokeAllActiveAsync(Guid employeeId, DateTimeOffset now)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        HrDbContext isolatedDb = scope.ServiceProvider.GetRequiredService<HrDbContext>();

        for (int attempt = 1; ; attempt++)
        {
            List<Domain.Identity.RefreshToken> allActive = await isolatedDb.RefreshTokens
                .Where(t => t.EmployeeId == employeeId && t.RevokedAt == null)
                .ToListAsync(CancellationToken.None);
            foreach (Domain.Identity.RefreshToken active in allActive)
            {
                active.Revoke(now);
            }

            try
            {
                await isolatedDb.SaveChangesAsync(CancellationToken.None);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < ReuseRevokeAttempts)
            {
                // A password change, reset or access revocation got to one of these rows first.
                isolatedDb.ChangeTracker.Clear();
            }
        }
    }
}

/// <summary>"Refresh or end this employee's sessions" - an <see cref="AdvisoryLockKey"/> under its own tag,
/// taken by refresh and logout.</summary>
internal static class RefreshTokenLock
{
    private const long NamespaceTag = 0x5254; // "RT"

    public static long KeyFor(Guid employeeId) => AdvisoryLockKey.For(NamespaceTag, employeeId);
}
