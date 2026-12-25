using Hr.Domain.Errors;
using SharedKernel;

namespace Hr.Domain.Identity;

/// <summary>
/// New in this port - replaces <c>dbo.UserSessions</c> for the stateless API (see
/// <c>HR-IDENTITY-MODULE-PLAN.md</c> §5). The WPF app polled a long-lived session row to enforce
/// idle timeout and forced logout; the API instead issues a short-lived access token (H3) plus a
/// rotating refresh token stored here. Derives <see cref="Entity"/> - a genuine aggregate with a
/// lifecycle (issued, rotated, revoked), unlike the lookup tables.
/// </summary>
internal sealed class RefreshToken : Entity
{
    private RefreshToken()
    {
    }

    private RefreshToken(
        Guid employeeId, string tokenHash, DateTimeOffset expiresAt, string securityStampSnapshot,
        Guid sessionId, DateTimeOffset sessionStartedAt)
    {
        EmployeeId = employeeId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
        SecurityStampSnapshot = securityStampSnapshot;
        SessionId = sessionId;
        SessionStartedAt = sessionStartedAt;
    }

    public Guid EmployeeId { get; private set; }

    /// <summary>Never the raw token - a SHA-256 hash of it, so a leaked database row cannot be
    /// replayed as a bearer credential the way a leaked raw token could.</summary>
    public string TokenHash { get; private set; } = null!;

    /// <summary>A3: the employee's <c>AspNetUsers.SecurityStamp</c> at the moment this token was
    /// issued. <c>RefreshTokenHandler</c> (in <c>Hr.Application</c>) compares this against the
    /// employee's CURRENT stamp on every refresh and rejects a mismatch - a password
    /// change or an admin reset bumps the stamp (ASP.NET Core Identity's own
    /// <c>UpdatePasswordHash</c> does this automatically), so a refresh token issued before that
    /// change stops minting new access tokens immediately rather than for up to 14 more days.
    /// The rotated replacement token snapshots the freshly-read stamp at rotation time, not the
    /// presented token's own (stale) one.</summary>
    public string SecurityStampSnapshot { get; private set; } = null!;

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>SEC-3: one sign-in and every token rotated from it share this id. Logout revokes the
    /// whole session; a refresh carries it over.</summary>
    public Guid SessionId { get; private set; }

    /// <summary>SEC-3: when the session's sign-in happened. A refresh never extends a session past
    /// this plus <c>Auth:SessionMaxHours</c> (one work day).</summary>
    public DateTimeOffset SessionStartedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>Rotation chain: the token that replaced this one, so a reused (already-rotated)
    /// refresh token is detectable - its own row is revoked, and presenting it again is a signal
    /// worth treating as compromise (H3 rejects it and revokes every active token of the employee),
    /// unless it is a retry (<see cref="CanBeRetried"/>). Null on a token revoked without a
    /// replacement: logout, a password change, or a sibling nobody used.</summary>
    public Guid? ReplacedByTokenId { get; private set; }

    /// <summary>Named to avoid colliding with <c>Entity.IsActive</c> (soft-delete semantics this
    /// entity does not use - a refresh token is revoked, never soft-deleted) rather than shadow
    /// it with a different meaning under the same name.</summary>
    public bool IsRevoked => RevokedAt is not null;

    public static Result<RefreshToken> Issue(
        Guid employeeId, string tokenHash, DateTimeOffset expiresAt, string securityStampSnapshot,
        Guid sessionId, DateTimeOffset sessionStartedAt)
    {
        if (employeeId == Guid.Empty || sessionId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(tokenHash))
        {
            return DomainErrors.ValueRequired;
        }

        if (securityStampSnapshot is null)
        {
            return DomainErrors.ValueRequired;
        }

        return new RefreshToken(employeeId, tokenHash, expiresAt, securityStampSnapshot, sessionId, sessionStartedAt);
    }

    public void Revoke(DateTimeOffset now, Guid? replacedByTokenId = null)
    {
        RevokedAt = now;
        ReplacedByTokenId = replacedByTokenId;
    }

    /// <summary>True while a replaced token may be presented again because its answer was lost: it has
    /// a replacement and was revoked at most <paramref name="window"/> ago (zero = never). The caller
    /// also checks that the replacement itself is still unused.</summary>
    public bool CanBeRetried(DateTimeOffset now, TimeSpan window) =>
        window > TimeSpan.Zero
        && ReplacedByTokenId is not null
        && RevokedAt is { } revokedAt
        && now - revokedAt <= window;
}
