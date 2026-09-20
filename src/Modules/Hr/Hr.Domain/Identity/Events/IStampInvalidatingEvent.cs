using SharedKernel;

namespace Hr.Domain.Identity.Events;

/// <summary>
/// Marks a domain event that must bump <c>AspNetUsers.SecurityStamp</c> for
/// <see cref="AffectedUserId"/> when dispatched (ACCESS-MANAGEMENT §7). FR-ROL-005 requires
/// 60-second worst-case propagation of a permission/role/status change to an open session; since
/// this project's session is a JWT, "bumping the stamp" means the next refresh (and the token's
/// own short expiry) picks up the change - within one request, not just the next refresh, via
/// SEC-1/A2's per-request security-stamp revalidation (<c>Api/Authentication/
/// TokenSessionRevalidation.OnTokenValidatedAsync</c>, reading through
/// <c>ITokenSessionValidator</c>). FIX-2 (Part E): this used to credit "H3" for the per-request
/// check - wrong, H3 only issues/validates the access token itself; the per-request DB-backed
/// revalidation this comment actually describes is SEC-1/A2's own, later contribution, and did
/// not exist when this interface was first declared.
/// </summary>
internal interface IStampInvalidatingEvent : IDomainEvent
{
    Guid AffectedUserId { get; }
}
