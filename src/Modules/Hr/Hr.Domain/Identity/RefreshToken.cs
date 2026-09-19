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

    private RefreshToken(Guid employeeId, string tokenHash, DateTimeOffset expiresAt)
    {
        EmployeeId = employeeId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
    }

    public Guid EmployeeId { get; private set; }

    /// <summary>Never the raw token - a SHA-256 hash of it, so a leaked database row cannot be
    /// replayed as a bearer credential the way a leaked raw token could.</summary>
    public string TokenHash { get; private set; } = null!;

    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>Rotation chain: the token that replaced this one, so a reused (already-rotated)
    /// refresh token is detectable - its own row is revoked, and presenting it again is a signal
    /// worth treating as compromise (H3 rejects it and revokes the whole chain).</summary>
    public Guid? ReplacedByTokenId { get; private set; }

    /// <summary>Named to avoid colliding with <c>Entity.IsActive</c> (soft-delete semantics this
    /// entity does not use - a refresh token is revoked, never soft-deleted) rather than shadow
    /// it with a different meaning under the same name.</summary>
    public bool IsRevoked => RevokedAt is not null;

    public static RefreshToken Issue(Guid employeeId, string tokenHash, DateTimeOffset expiresAt)
    {
        if (employeeId == Guid.Empty)
        {
            throw new ArgumentException("Employee id cannot be empty.", nameof(employeeId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        return new RefreshToken(employeeId, tokenHash, expiresAt);
    }

    public void Revoke(DateTimeOffset now, Guid? replacedByTokenId = null)
    {
        RevokedAt = now;
        ReplacedByTokenId = replacedByTokenId;
    }
}
