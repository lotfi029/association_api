using System.Security.Cryptography;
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

    public static (string RawToken, RefreshToken Entity) Issue(Guid employeeId, DateTimeOffset now, int expiryDays)
    {
        string rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(RawTokenBytes));
        string hash = Hash(rawToken);
        var entity = RefreshToken.Issue(employeeId, hash, now.AddDays(expiryDays));
        return (rawToken, entity);
    }

    public static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));
}
