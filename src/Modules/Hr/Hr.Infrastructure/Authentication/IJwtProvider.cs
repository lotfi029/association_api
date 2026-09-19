using Hr.Domain.Identity;

namespace Hr.Infrastructure.Authentication;

internal interface IJwtProvider
{
    /// <summary>Issues an access token carrying the caller's role names and effective
    /// permissions, with <c>exp = min(now + ExpiryMinutes, validUntil)</c> - the token must not
    /// outlive the permission set it carries (H3's critical requirement; see
    /// <c>Hr.Domain.Access.PermissionSet.ValidUntil</c>'s own doc comment for why).</summary>
    Task<(string Token, DateTimeOffset ExpiresAt)> GenerateTokenAsync(
        Employee user, IEnumerable<string> roles, CancellationToken ct = default);

    /// <summary>The token's <c>sub</c> claim if the signature, issuer, and audience are valid, or
    /// <see langword="null"/> otherwise. <paramref name="validateLifetime"/> defaults to
    /// <see langword="true"/>; the refresh flow does not need <see langword="false"/> here the way
    /// dms-modular's does, because refresh authenticates by the separate, opaque refresh-token
    /// hash (<see cref="RefreshToken"/>), never by re-parsing the (possibly expired) access
    /// token.</summary>
    string? ValidateToken(string token, bool validateLifetime = true);
}
