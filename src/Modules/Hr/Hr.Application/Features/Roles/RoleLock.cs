using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Hr.Application.Features.Roles;

/// <summary>Giving a role and deleting it exclude each other: both lock the role's row FOR UPDATE before they first read it, so a
/// member is counted before the delete, or the role is no longer there to give. The membership key cascades, so without this a
/// role given in between would be taken away silently. A change of the role takes the lock as well, so that its version is compared
/// with the last one (<see cref="RoleVersion"/>). An unknown id locks nothing.</summary>
internal static class RoleLock
{
    public static Task AcquireAsync(HrDbContext db, Guid roleId, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM hr."AspNetRoles" WHERE "Id" = {roleId} FOR UPDATE""").ToListAsync(ct);
}
