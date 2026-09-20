namespace Hr.Domain.Access;

/// <summary>
/// The cached effective-permission set for one user (ACCESS-MANAGEMENT §6.2, §7). Immutable - a
/// change in state produces a new instance from the pure <see cref="PermissionEvaluator"/>.
/// </summary>
internal sealed class PermissionSet
{
    public PermissionSet(Guid userId, IReadOnlySet<string> permissions, string stamp, DateTimeOffset validUntil)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User id cannot be empty.", nameof(userId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(stamp);
        UserId = userId;
        Permissions = permissions;
        Stamp = stamp;
        ValidUntil = validUntil;
    }

    public Guid UserId { get; }

    /// <summary>The effective set after roles, overrides, expiry and implications.</summary>
    public IReadOnlySet<string> Permissions { get; }

    /// <summary><c>AspNetUsers.SecurityStamp</c> at the moment this set was computed.</summary>
    public string Stamp { get; }

    /// <summary>
    /// The soonest <c>ExpiresAt</c> among the user's live overrides at computation time
    /// (<see cref="DateTimeOffset.MaxValue"/> if none). <b>The single most important member on
    /// this type</b> - without it, a grant that expires Thursday 17:00 keeps working in an
    /// already-issued access token indefinitely, because nothing shortens the token's own expiry
    /// at that instant. H3's <c>exp = min(now + 15min, validUntil)</c> is what this member exists
    /// to feed.
    /// </summary>
    public DateTimeOffset ValidUntil { get; }

    public bool Has(string permission) => Permissions.Contains(permission);
}
