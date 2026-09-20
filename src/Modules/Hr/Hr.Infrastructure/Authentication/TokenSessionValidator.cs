using Hr.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Authentication;

/// <summary>
/// SEC-1/A2. One indexed primary-key read per authenticated request, accepted deliberately rather
/// than cached: caching the stamp would reintroduce a smaller version of the exact defect this
/// fix closes (C2 in the review - "the whole security-stamp-invalidation mechanism bumps a value
/// that nothing on the request path reads"), and <c>Employee.RevokeAccess</c>'s own doc comment
/// already commits to "live sessions invalidated within 60 s" - a cache would spend that budget
/// for nothing. Every authenticated route already opens a scoped <see cref="HrDbContext"/> and
/// queries through it; one more indexed lookup on an already-open pooled connection is not the
/// bottleneck. <c>EffectivePermissionService</c> has no cache either (recomputes on every call) -
/// this follows the same, already-established shape.
/// </summary>
internal sealed class TokenSessionValidator(HrDbContext db) : ITokenSessionValidator
{
    public async Task<TokenSessionState?> GetAsync(Guid employeeId, CancellationToken ct) =>
        await db.Users
            .Where(u => u.Id == employeeId)
            .Select(u => new TokenSessionState(u.SecurityStamp ?? string.Empty, u.MustChangePassword))
            .FirstOrDefaultAsync(ct);
}
