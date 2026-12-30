using Hr.Domain.Errors;
using Hr.Domain.Identity;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>Which state of a role a save was made from (association_docs#265): its <c>ConcurrencyStamp</c>, renewed when a route
/// changes its name, description or permissions, and when <c>RoleClaimSeeder</c> adds permissions to it. Compared under
/// <see cref="RoleLock"/>, so of two saves from the same state the second is refused.
/// <para>The older one-time <c>Seed.*</c> steps (<c>RolesRedesignSeeder</c>, <c>KitchenRoleSeeder</c>, <c>InventoryRoleSeeder</c>,
/// <c>EntriesPartiesCleanupSeeder</c> and the other cleanup steps) change role claims without renewing it; they have already run
/// where their marker is written.</para></summary>
internal static class RoleVersion
{
    /// <summary>A role that was never changed has no stamp; it needs a version all the same.</summary>
    public static string Of(string? concurrencyStamp) => concurrencyStamp ?? "0";

    /// <summary><paramref name="expected"/> null: the caller names no version, so nothing is checked.</summary>
    public static bool IsStale(AppRole role, string? expected) => expected is not null && expected != Of(role.ConcurrencyStamp);

    /// <summary>For a change of the permissions alone: <c>RoleManager.UpdateAsync</c> renews the stamp itself.</summary>
    public static void Renew(AppRole role) => role.RenewVersion();
}
