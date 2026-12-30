using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Receivers;

namespace Hr.Infrastructure.Access;

/// <summary><see cref="ScopeExtensions.ApplyScope"/> of the employees page, for people who are not signed in (association_docs#303):
/// who sees every employee reaches every department, and who manages departments reaches those. One who only sees themself
/// reaches none.</summary>
internal sealed class DepartmentReach(HrDbContext db, IEffectivePermissionService permissions, IPermissionRegistry registry, TimeProvider timeProvider)
    : IDepartmentReach
{
    private const string View = HrPermissions.Employees.View;

    public async Task<IReadOnlyDictionary<Guid, Reach>> GetAsync(IReadOnlyCollection<Guid> employeeIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. employeeIds.Distinct()];
        IReadOnlyDictionary<Guid, IReadOnlySet<string>> held = await permissions.GetPermissionNamesAsync(ids, ct);

        string[] givesView = [.. registry.All.Select(p => p.Permission).Where(name => name == View || registry.ImplicationsOf(name).Contains(View))];
        ILookup<Guid, string> grantingRoles = (await (
                from ur in db.UserRoles
                join r in db.Roles on ur.RoleId equals r.Id
                where ids.Contains(ur.UserId)
                    && db.RoleClaims.Any(rc => rc.RoleId == r.Id && rc.ClaimType == PermissionClaim.Type && givesView.Contains(rc.ClaimValue!))
                select new { ur.UserId, Name = r.Name! }).ToListAsync(ct))
            .ToLookup(r => r.UserId, r => r.Name);

        DateTimeOffset now = timeProvider.GetUtcNow();
        HashSet<Guid> grantedDirectly = await db.UserPermissionOverrides
            .Where(o => ids.Contains(o.UserId) && o.IsGranted && o.Permission == View && (o.ExpiresAt == null || o.ExpiresAt > now))
            .Select(o => o.UserId)
            .ToHashSetAsync(ct);

        ILookup<Guid, Guid> managed = (await db.Departments
                .Where(d => d.ManagerId != null && ids.Contains(d.ManagerId.Value))
                .Select(d => new { ManagerId = d.ManagerId!.Value, d.Id })
                .ToListAsync(ct))
            .ToLookup(d => d.ManagerId, d => d.Id);

        return ids.ToDictionary(id => id, id =>
            held[id].Contains(View) && !ScopeRule.IsLimited(grantingRoles[id].ToHashSet(), grantedDirectly.Contains(id))
                ? Reach.Everything
                : new Reach(false, managed[id].ToHashSet()));
    }
}
