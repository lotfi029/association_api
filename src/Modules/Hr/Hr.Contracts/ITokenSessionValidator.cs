namespace Hr.Contracts;

/// <summary>
/// SEC-1/A2: the live, per-request revalidation read Api's <c>OnTokenValidated</c> hook performs
/// on every authenticated request - the mechanism that makes a revoked, deactivated,
/// role-stripped or password-changed user's already-issued access token stop working immediately
/// rather than for up to <c>JwtOptions.ExpiryMinutes</c> longer. Declared here, not in
/// <c>Hr.Infrastructure</c>, because <c>Api</c> cannot name <c>Employee</c> (internal - only
/// <c>Hr.Contracts</c> types are public), the same reason <see cref="IEmployeeContext"/> is
/// declared here rather than where it is implemented.
/// <para>
/// One indexed primary-key read per request is accepted deliberately, not cached - a cache on the
/// revocation path is exactly the trade this fix exists to undo; see
/// <c>TokenSessionValidator</c>'s own doc comment (<c>Hr.Infrastructure</c>) for the full
/// reasoning.
/// </para>
/// </summary>
public interface ITokenSessionValidator
{
    /// <summary>
    /// <see langword="null"/> means the user no longer exists - the token names an employee row
    /// that has since been deleted (never happens under BR-007's soft-delete-only rule, but the
    /// caller still treats it as "reject the token" rather than assuming the row is always there).
    /// </summary>
    Task<TokenSessionState?> GetAsync(Guid employeeId, CancellationToken ct);
}

/// <summary>The two live facts <see cref="ITokenSessionValidator.GetAsync"/> reads fresh on every
/// request: the current security stamp (compared against the token's own <c>security_stamp</c>
/// claim) and whether a forced password change is outstanding (compared against the token's own
/// <c>must_change_password</c> claim).</summary>
public sealed record TokenSessionState(string SecurityStamp, bool MustChangePassword);

/// <summary>The JWT claim types this module's token carries beyond the standard registered set -
/// shared between the issuer (<c>JwtProvider</c>, <c>Hr.Infrastructure</c>) and the per-request
/// revalidation hook (<c>Api/DI.cs</c>'s <c>OnTokenValidated</c>) so neither side risks the string
/// literal drifting apart from the other, the same reasoning
/// <c>BuildingBlocks.PermissionClaim.Type</c> already established for the permission claim.</summary>
public static class TokenClaims
{
    public const string SecurityStamp = "security_stamp";
    public const string MustChangePassword = "must_change_password";
}
