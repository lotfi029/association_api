using System.Security.Cryptography;
using BuildingBlocks.Persistence;
using Hr.Domain.Identity;
using Microsoft.Extensions.Options;

namespace Hr.Infrastructure.Authentication;

/// <summary>
/// Generates a raw refresh token (returned to the client, never stored) and the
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
    /// password change or admin reset that happened in between.</summary>
    public static (string RawToken, RefreshToken Entity) Issue(
        Guid employeeId, DateTimeOffset now, int expiryDays, string securityStampSnapshot)
    {
        string rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(RawTokenBytes));
        string hash = Hash(rawToken);
        RefreshToken entity = RefreshToken.Issue(employeeId, hash, now.AddDays(expiryDays), securityStampSnapshot).ValueOrThrow();
        return (rawToken, entity);
    }

    public static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));
}
