using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Contracts;
using Hr.Domain.Access;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Access;

/// <summary>
/// <see cref="IEmployeeContext"/>'s implementation - the algorithm H1's own doc comment on the
/// interface already pinned down, read from Association's real
/// <c>CurrentUser.ComputeScopeLimitedAsync</c> before H1 was written. Registered scoped
/// (per-request), matching <c>ICurrentUser</c>'s own lifetime.
/// <para>
/// <b><see cref="IsScopeLimitedFor"/> is synchronous by interface contract</b> (H1's own
/// declaration - a boundary this type does not get to change), but its answer needs two DB reads.
/// Resolved with genuinely synchronous EF Core calls (<c>ToList()</c>, not <c>.Result</c>/
/// <c>.Wait()</c> on a <c>Task</c>) on first access, cached for the rest of this request - EF Core
/// supports a real synchronous query path, and this is a per-request object making at most two
/// small queries once, not a general excuse to drop <c>async</c>. CLAUDE.md's "no <c>.Result</c>,
/// no <c>.Wait()</c>" rule is about blocking on an already-started asynchronous operation; this
/// never starts one.
/// </para>
/// </summary>
internal sealed class EmployeeContext(HrDbContext db, ICurrentUser currentUser, IPermissionRegistry registry, TimeProvider timeProvider)
    : IEmployeeContext
{
    private List<Guid>? _managedDepartmentIds;
    private Dictionary<string, HashSet<string>>? _grantingRolesByPermission;
    private HashSet<string>? _directOverrideGrants;

    // FIX-2 (Part E): was Guid.Parse(currentUser.UserId!) - a malformed or missing claim threw an
    // unhandled FormatException/ArgumentNullException that GlobalExceptionHandler could only map
    // to a generic 500. Every real route requires authentication before this is ever touched, so
    // this should never actually fire in practice - but "should never happen" is exactly the case
    // that deserves a clean, recognisable failure instead of an opaque one, per CLAUDE.md's own
    // Result-over-throw preference for anything a caller could plausibly trigger.
    public Guid EmployeeId => Guid.TryParse(currentUser.UserId, out Guid id)
        ? id
        : throw new InvalidPrincipalException("The authenticated principal's user id claim is missing or malformed.");

    public IReadOnlyCollection<Guid> ManagedDepartmentIds =>
        _managedDepartmentIds ??= db.Departments.Where(d => d.ManagerId == EmployeeId).Select(d => d.Id).ToList();

    public bool IsScopeLimitedFor(string permission)
    {
        EnsureLoaded();

        // A direct per-user grant (H5's UserPermissionOverride) is never scope-limited,
        // regardless of what role also grants it - matches the source: an explicit personal
        // grant is org-wide by construction, not inherited scope-limiting from a role.
        if (_directOverrideGrants!.Contains(permission))
        {
            return false;
        }

        // RV1 (HR-H3, N7): the Employee role is not an elevated grant - it holds only self-service
        // permissions (none since HR-REDESIGN removed the leave ones), so it never widens scope on its own.
        // Limited = the granting roles minus Employee are empty (an Employee-only grant is
        // self-scoped, as ApplyScope already is for a user who manages no department) or exactly
        // {Manager}. Before RV1 only exactly {Manager} was limited, so {Employee} and
        // {Manager, Employee} were org-wide. A permission no role grants (held only by
        // implication from a direct override) stays not limited, as before.
        if (!_grantingRolesByPermission!.TryGetValue(permission, out HashSet<string>? grantingRoles))
        {
            return false;
        }

        var elevated = new HashSet<string>(grantingRoles, StringComparer.Ordinal);
        elevated.Remove(SystemRoleNames.Employee);
        return elevated.Count == 0 || elevated.Count == 1 && elevated.Contains(SystemRoleNames.Manager);
    }

    private void EnsureLoaded()
    {
        if (_grantingRolesByPermission is not null)
        {
            return;
        }

        Guid employeeId = EmployeeId;

        var roleClaims = (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            join rc in db.RoleClaims on r.Id equals rc.RoleId
            where ur.UserId == employeeId && rc.ClaimType == PermissionClaim.Type
            select new { RoleName = r.Name!, Permission = rc.ClaimValue! }).ToList();

        _grantingRolesByPermission = PermissionEvaluator.BuildGrantingRolesMap(
            [.. roleClaims.Select(x => (x.RoleName, x.Permission))], registry);

        DateTimeOffset now = timeProvider.GetUtcNow();
        _directOverrideGrants = db.UserPermissionOverrides
            .Where(o => o.UserId == employeeId && o.IsGranted && (o.ExpiresAt == null || o.ExpiresAt > now))
            .Select(o => o.Permission)
            .ToHashSet();
    }
}
