using BuildingBlocks;
using Hr.Contracts;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Hr.Application.Features.Employees;

/// <summary><c>RoleNamesAr</c> of the employees list and of a person's file: one rule for who reads them, one read.</summary>
internal static class PersonRoleNames
{
    /// <summary>The Arabic names of the roles each person holds, in name order; null for a caller who may not read a person's
    /// roles elsewhere (<c>GET /api/employees/{id}/roles</c> or <c>GET /api/roles/{id}/members</c>). The caller must already have
    /// scope-checked <paramref name="employeeIds"/>.</summary>
    public static async Task<ILookup<Guid, string>?> LoadAsync(
        HrDbContext db, ICurrentUser currentUser, Guid[] employeeIds, CancellationToken ct)
    {
        if (!currentUser.HasPermission(HrPermissions.Employees.AssignRoles) && !currentUser.HasPermission(IdentityPermissions.Roles.View))
        {
            return null;
        }

        return (await db.UserRoles
                .Where(ur => employeeIds.Contains(ur.UserId))
                .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, Name = r.NameAr ?? r.Name! })
                .OrderBy(r => r.Name)
                .ToListAsync(ct))
            .ToLookup(r => r.UserId, r => r.Name);
    }
}
