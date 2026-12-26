using BuildingBlocks;
using BuildingBlocks.Access;
using Hr.Contracts.Roles;
using Hr.Domain.Identity;
using Hr.Infrastructure;
using Hr.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Hr.Application.Features.Roles;

/// <summary>RR: the role rows of the roles list and of an employee, each with where it stands against <see cref="RoleCatalog"/>.</summary>
internal static class RoleSummaries
{
    public static async Task<IReadOnlyList<RoleSummary>> LoadAsync(
        HrDbContext db, IQueryable<AppRole> roles, IPermissionRegistry registry, CancellationToken ct)
    {
        List<AppRole> rows = await roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct);
        Guid[] ids = [.. rows.Select(r => r.Id)];
        ILookup<Guid, string> held = (await db.RoleClaims
                .Where(c => ids.Contains(c.RoleId) && c.ClaimType == PermissionClaim.Type)
                .Select(c => new { c.RoleId, c.ClaimValue })
                .ToListAsync(ct))
            .ToLookup(c => c.RoleId, c => c.ClaimValue!);

        return [.. rows.Select(r =>
        {
            DefaultRole? definition = RoleCatalog.Find(r.Name);
            return new RoleSummary(
                r.Id, r.Name!, r.NameAr, r.Description, r.IsSystemRole,
                definition?.Area, definition is not null, MatchesDefault(definition, held[r.Id], registry));
        })];
    }

    public static bool? MatchesDefault(DefaultRole? definition, IEnumerable<string> held, IPermissionRegistry registry) =>
        definition is null ? null : RoleCatalog.PermissionsOf(definition, registry).ToHashSet(StringComparer.Ordinal).SetEquals(held);
}
