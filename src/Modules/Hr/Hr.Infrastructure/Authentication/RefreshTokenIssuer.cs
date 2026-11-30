using System.Security.Cryptography;
using BuildingBlocks.Persistence;
using Hr.Domain.Identity;

namespace Hr.Infrastructure.Authentication;

/// <summary>
/// Generates a raw refresh token (sent to the browser as an HttpOnly cookie, never stored) and the
/// <see cref="RefreshToken"/> row that stores only its SHA-256 hash - so a leaked database row
/// cannot be replayed as a bearer credential the way a leaked raw token could (the same reasoning
/// <see cref="RefreshToken.TokenHash"/>'s own doc comment gives).
/// </summary>
internal static class RefreshTokenIssuer
{
    private const int RawTokenBytes = 32;

    /// <summary>A3: <paramref name="securityStampSnapshot"/> is the employee's CURRENT
    /// <c>SecurityStamp</c> at issue time - the caller must read it fresh (never reuse a value
    /// captured earlier in the request), since it is what lets a future refresh detect a
    /// password change or admin reset that happened in between.
    /// <para>SEC-3: the token expires at the earlier of the idle limit and the session's end, so
    /// one expiry check covers both.</para></summary>
    public static (string RawToken, RefreshToken Entity) Issue(
        Guid employeeId, DateTimeOffset now, AuthSessionOptions options, string securityStampSnapshot,
        Guid sessionId, DateTimeOffset sessionStartedAt)
    {
        string rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(RawTokenBytes));
        string hash = Hash(rawToken);
        DateTimeOffset sessionEnd = SessionEnd(sessionStartedAt, options);
        DateTimeOffset idleEnd = now.AddMinutes(options.IdleMinutes);
        DateTimeOffset expiresAt = idleEnd < sessionEnd ? idleEnd : sessionEnd;
        RefreshToken entity = RefreshToken.Issue(
            employeeId, hash, expiresAt, securityStampSnapshot, sessionId, sessionStartedAt).ValueOrThrow();
        return (rawToken, entity);
    }

    public static DateTimeOffset SessionEnd(DateTimeOffset sessionStartedAt, AuthSessionOptions options) =>
        sessionStartedAt.AddHours(options.SessionMaxHours);

    public static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));
}
