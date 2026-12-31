using Hr.Contracts;
using Hr.Domain.Enums;
using Hr.Domain.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Hr.Infrastructure.Access;

/// <summary>Reads through <see cref="UserManager{TUser}.Users"/>, as <see cref="EmployeeDirectory"/> does and for its reason: this is
/// organization-wide, never a manager's view of employees.</summary>
internal sealed class EmployeeAccessReader(UserManager<Employee> userManager, HrDbContext db, IEffectivePermissionService permissions) : IEmployeeAccessReader
{
    public Task<IReadOnlyList<EmployeeAccess>> GetAllAsync(CancellationToken ct = default) => ReadAsync(userManager.Users, ct);

    public async Task<EmployeeAccess?> GetAsync(Guid employeeId, CancellationToken ct = default) =>
        (await ReadAsync(userManager.Users.Where(e => e.Id == employeeId), ct)).SingleOrDefault();

    private async Task<IReadOnlyList<EmployeeAccess>> ReadAsync(IQueryable<Employee> employees, CancellationToken ct)
    {
        Guid[] ids = await employees
            .Where(e => e.HasSystemAccess && e.EmploymentStatus == EmploymentStatus.Active)
            .Select(e => e.Id)
            .ToArrayAsync(ct);
        HashSet<Guid> admins = await db.UserRoles
            .Where(ur => ids.Contains(ur.UserId) && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == SystemRoleNames.Admin))
            .Select(ur => ur.UserId)
            .ToHashSetAsync(ct);

        IReadOnlyDictionary<Guid, IReadOnlySet<string>> held = await permissions.GetPermissionNamesAsync(ids, ct);
        return [.. ids.Select(id => new EmployeeAccess(id, admins.Contains(id), held[id]))];
    }
}
