using Kitchen.Contracts;
using Kitchen.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Infrastructure.Access;

/// <summary>
/// Mirrors <c>Inventory.Infrastructure.Access.WarehouseScopeGuard</c>'s own shape exactly - a
/// by-id write path that needs a second, tracked fetch calls this instead of chaining
/// <c>ApplyKitchenScope</c> inline. Checks the kitchen itself, not one of the twelve
/// <c>ApplyKitchenScope</c>-scoped entities - a kitchen's own id IS the scope unit.
/// <c>NotFound</c>, never <c>Forbidden</c> - a kitchen outside scope must be indistinguishable
/// from one that does not exist.
/// </summary>
internal static class KitchenScopeGuard
{
    public static async Task<Result> EnsureKitchenInScopeAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, Guid kitchenId, CancellationToken ct)
    {
        bool inScope = kitchenContext.HasAllKitchens
            ? await db.Kitchens.AnyAsync(k => k.Id == kitchenId, ct)
            : kitchenContext.StaffedKitchenIds.Contains(kitchenId)
                && await db.Kitchens.AnyAsync(k => k.Id == kitchenId, ct);

        return inScope ? Result.Success() : Result.Failure(KitchenErrors.NotFound);
    }

    /// <summary>The WRITE-side gate, mirroring <c>WarehouseScopeGuard.EnsureWarehouseWritableAsync</c>.
    /// A staff member of the kitchen can always write to it regardless of
    /// <see cref="IKitchenContext.HasAllKitchens"/>; a non-staff caller needs
    /// <see cref="IKitchenContext.CanOperateAllKitchens"/>, never <c>HasAllKitchens</c> alone.
    /// <para>
    /// <b>FIX-1 (A8, SE N8):</b> after the scope check (404 first - an out-of-scope kitchen stays indistinguishable from a
    /// missing one), an <b>inactive</b> kitchen refuses user writes with 409 <c>Kitchen.Inactive</c> (a closed season
    /// deactivated it - activate a new season first). <paramref name="allowInactive"/> is the prompt's
    /// <c>EnsureKitchenManageableAsync</c>: scope only, for the season handlers that must work on an inactive kitchen
    /// (create/update, activate, close, season sponsors). Kept as a parameter of this gate rather than a new method so
    /// AMS0002's gate-name list stays unchanged. Inbox handlers, jobs and <c>SetKitchenActive</c> never call this guard.
    /// </para></summary>
    public static async Task<Result> EnsureKitchenWritableAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, Guid kitchenId, CancellationToken ct, bool allowInactive = false)
    {
        bool canWriteThere = kitchenContext.StaffedKitchenIds.Contains(kitchenId) || kitchenContext.CanOperateAllKitchens;
        bool? active = !canWriteThere
            ? null
            // RV4 (KIT-L2): a user write reads the kitchen row FOR SHARE (held to the end of the transaction), so a
            // season close - which takes the same row FOR UPDATE before its close check - waits for in-flight writes
            // and every later write sees the kitchen inactive. Lock order (N12): kitchen row -> readiness advisory ->
            // document rows. KV2-RV (12): the allowInactive path (season writes, deletes) holds it FOR SHARE too; a
            // handler that writes the kitchen row takes it FOR UPDATE before this guard (close, activate).
            : (await db.Database
                    .SqlQuery<bool>($"SELECT \"IsActive\" AS \"Value\" FROM kit.\"Kitchens\" WHERE \"Id\" = {kitchenId} FOR SHARE")
                    .ToListAsync(ct))
                    .Select(a => (bool?)a)
                    .FirstOrDefault();

        if (active is null)
        {
            return Result.Failure(KitchenErrors.NotFound);
        }

        return active.Value || allowInactive ? Result.Success() : Result.Failure(KitchenErrors.Inactive);
    }
}
