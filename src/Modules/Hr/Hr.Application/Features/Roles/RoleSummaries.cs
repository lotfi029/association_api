using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Application.Features.Employees;
using Hr.Contracts;
using Hr.Contracts.Roles;
using Hr.Domain.Access;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Hr.Application.Features.Roles;

/// <summary>RR: the role rows of the roles list and of an employee, each with where it stands against <see cref="RoleCatalog"/>.</summary>
internal static class RoleSummaries
{
    public static async Task<IReadOnlyList<RoleSummary>> LoadAsync(
        HrDbContext db, IQueryable<AppRole> roles, IPermissionRegistry registry, ICurrentUser currentUser, CancellationToken ct)
    {
        List<AppRole> rows = await roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
        Guid[] ids = [.. rows.Select(r => r.Id)];
        ILookup<Guid, string> held = (await db.RoleClaims
                .Where(c => ids.Contains(c.RoleId) && c.ClaimType == PermissionClaim.Type)
                .Select(c => new { c.RoleId, c.ClaimValue })
                .ToListAsync(ct))
            .ToLookup(c => c.RoleId, c => c.ClaimValue!);
        Dictionary<Guid, int> members = await db.UserRoles
            .Where(m => ids.Contains(m.RoleId))
            .GroupBy(m => m.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(m => m.RoleId, m => m.Count, ct);

        // MayGive: the route permission of AssignRole and RemoveRole, then the guard both run on the role.
        bool givesRoles = currentUser.HasPermission(HrPermissions.Employees.AssignRoles);

        return [.. rows.Select(r =>
        {
            DefaultRole? definition = RoleCatalog.Find(r.Name);
            return new RoleSummary(
                r.Id, r.Name!, r.NameAr, r.Description, r.IsSystemRole,
                definition?.Area, definition is not null, MatchesDefault(definition, held[r.Id], registry),
                members.GetValueOrDefault(r.Id), PermissionEvaluator.ExpandImplications(held[r.Id], registry).Count,
                givesRoles && PrivilegeGuard.EnsureRoleWithinActor(currentUser, r, held[r.Id]).IsSuccess);
        })];
    }

    /// <summary>By what the role allows (association_docs#185): without a permission that another one it holds implies, it still
    /// allows the same and still matches.</summary>
    public static bool? MatchesDefault(DefaultRole? definition, IEnumerable<string> held, IPermissionRegistry registry) =>
        definition is null
            ? null
            : PermissionEvaluator.ExpandImplications(RoleCatalog.PermissionsOf(definition, registry), registry)
                .SetEquals(PermissionEvaluator.ExpandImplications(held, registry));
}
