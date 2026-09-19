using SharedKernel;

namespace Hr.Domain.Identity.Events;

/// <summary>
/// Marks a domain event that must bump <c>AspNetUsers.SecurityStamp</c> for
/// <see cref="AffectedUserId"/> when dispatched (ACCESS-MANAGEMENT §7). FR-ROL-005 requires
/// 60-second worst-case propagation of a permission/role/status change to an open session; since
/// this project's session is a JWT, "bumping the stamp" means the next refresh (and, per H3's own
/// design, the token's own short expiry) picks up the change - see H3's per-request
/// security-stamp revalidation.
/// </summary>
internal interface IStampInvalidatingEvent : IDomainEvent
{
    Guid AffectedUserId { get; }
}
