using Hr.Domain.Errors;
using Hr.Domain.Identity;
using SharedKernel;

namespace Hr.Application.Features.Roles;

/// <summary>Which state of a role a save was made from (association_docs#265): its <c>ConcurrencyStamp</c>, renewed by every
/// change of its name, description or permissions. Compared under <see cref="RoleLock"/>, so of two saves from the same state
/// the second is refused.</summary>
internal static class RoleVersion
{
    /// <summary>A role that was never changed has no stamp; it needs a version all the same.</summary>
    public static string Of(string? concurrencyStamp) => concurrencyStamp ?? "0";

    /// <summary><paramref name="expected"/> null: the caller names no version, so nothing is checked.</summary>
    public static bool IsStale(AppRole role, string? expected) => expected is not null && expected != Of(role.ConcurrencyStamp);

    /// <summary>For a change of the permissions alone: <c>RoleManager.UpdateAsync</c> renews the stamp itself.</summary>
    public static void Renew(AppRole role) => role.ConcurrencyStamp = Guid.NewGuid().ToString();
}
