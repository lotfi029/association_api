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
    /// <see cref="IKitchenContext.CanOperateAllKitchens"/>, never <c>HasAllKitchens</c> alone.</summary>
    public static async Task<Result> EnsureKitchenWritableAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, Guid kitchenId, CancellationToken ct)
    {
        bool canWriteThere = kitchenContext.StaffedKitchenIds.Contains(kitchenId) || kitchenContext.CanOperateAllKitchens;
        bool writable = canWriteThere && await db.Kitchens.AnyAsync(k => k.Id == kitchenId, ct);

        return writable ? Result.Success() : Result.Failure(KitchenErrors.NotFound);
    }
}
