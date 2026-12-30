using BuildingBlocks;
using Hr.Contracts;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Hr.Application.Features.Employees;

/// <summary><c>RoleNamesAr</c> and <c>HasRole</c> of the employees list and of a person's file: one read for both, so they can't
/// disagree, and one rule for who gets the names.</summary>
internal sealed class PersonRoleNames
{
    private readonly ILookup<Guid, string> _held;
    private readonly bool _mayReadNames;

    private PersonRoleNames(ILookup<Guid, string> held, bool mayReadNames)
    {
        _held = held;
        _mayReadNames = mayReadNames;
    }

    /// <summary>The caller must already have scope-checked <paramref name="employeeIds"/>.</summary>
    public static async Task<PersonRoleNames> LoadAsync(
        HrDbContext db, ICurrentUser currentUser, Guid[] employeeIds, CancellationToken ct)
    {
        ILookup<Guid, string> held = (await db.UserRoles
                .Where(ur => employeeIds.Contains(ur.UserId))
                .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, Name = r.NameAr ?? r.Name! })
                .OrderBy(r => r.Name)
                .ToListAsync(ct))
            .ToLookup(r => r.UserId, r => r.Name);

        return new PersonRoleNames(held, MayRead(currentUser));
    }

    /// <summary>Whether the caller may read which roles a person holds: the one rule for the names and for the list's filter by a
    /// role (association_docs#266).</summary>
    public static bool MayRead(ICurrentUser currentUser) =>
        currentUser.HasPermission(HrPermissions.Employees.AssignRoles) || currentUser.HasPermission(IdentityPermissions.Roles.View);

    /// <summary>The Arabic names of the roles the person holds, in name order; null for a caller who may not read a person's
    /// roles elsewhere (<c>GET /api/employees/{id}/roles</c> or <c>GET /api/roles/{id}/members</c>).</summary>
    public IReadOnlyList<string>? NamesOf(Guid employeeId) => _mayReadNames ? [.. _held[employeeId]] : null;

    /// <summary>Whether the person holds at least one role, for every caller who may see the person.</summary>
    public bool HasRole(Guid employeeId) => _held.Contains(employeeId);
}
