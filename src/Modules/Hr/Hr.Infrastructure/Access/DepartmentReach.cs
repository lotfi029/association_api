using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Receivers;

namespace Hr.Infrastructure.Access;

/// <summary><see cref="ScopeExtensions.ApplyScope"/> of the employees page, for people who are not signed in (association_docs#303):
/// who sees every employee reaches every department, and who manages departments reaches those. One who only sees themself
/// reaches none.</summary>
internal sealed class DepartmentReach(HrDbContext db, IPermissionRegistry registry, TimeProvider timeProvider) : IDepartmentReach
{
    private const string View = HrPermissions.Employees.View;

    public async Task<IReadOnlyDictionary<Guid, Reach>> GetAsync(IReadOnlyDictionary<Guid, IReadOnlySet<string>> held, CancellationToken ct = default)
    {
        HashSet<Guid> everyDepartment = await WhoSeesEveryoneAsync([.. held.Where(p => p.Value.Contains(View)).Select(p => p.Key)], ct);
        Guid[] limited = [.. held.Keys.Except(everyDepartment)];
        ILookup<Guid, Guid> managed = limited.Length == 0
            ? Array.Empty<Guid>().ToLookup(id => id)
            : (await db.Departments
                .Where(d => d.ManagerId != null && limited.Contains(d.ManagerId.Value))
                .Select(d => new { ManagerId = d.ManagerId!.Value, d.Id })
                .ToListAsync(ct))
            .ToLookup(d => d.ManagerId, d => d.Id);

        return held.Keys.ToDictionary(id => id, id => everyDepartment.Contains(id) ? Reach.Everything : new Reach(false, managed[id].ToHashSet()));
    }

    /// <param name="ids">Who holds <see cref="View"/>: nobody else sees anyone but themself.</param>
    /// <param name="ct">Stops the read.</param>
    private async Task<HashSet<Guid>> WhoSeesEveryoneAsync(Guid[] ids, CancellationToken ct)
    {
        if (ids.Length == 0)
        {
            return [];
        }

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

        return [.. ids.Where(id => !ScopeRule.IsLimited(grantingRoles[id].ToHashSet(), grantedDirectly.Contains(id)))];
    }
}
