// KST (2026-12-03): kitchen staff were removed, so these gates no longer narrow by kitchen. They keep their parameters
// (hundreds of call sites, and AMS0002 recognises them by name) - the unused ones are deliberate.
#pragma warning disable IDE0060

using BuildingBlocks;
using Kitchen.Contracts;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Infrastructure.Access;

/// <summary>
/// KX (FR-017.7, review C1, X-D16): the scope of an extra-material APPROVER. <c>Kitchen.Extras.Approve</c> goes to
/// FinanceManager (and Admin), (before KST, kitchen staff and the cross-kitchen pair decided this) -
/// through <see cref="KitchenScopeGuard"/> every approve would be a 404 and the inbox empty. So a holder of
/// <c>Extras.Approve</c> acts on extras <b>organisation-wide, on extras only</b> (an intentional org-wide permission): the kitchen must exist, its row is read <c>FOR SHARE</c> (the same lock order as every
/// kitchen write: kitchen row → <c>KitchenReadinessLock</c> → document rows, R1), and an inactive kitchen still refuses
/// with 409 <c>Kitchen.Inactive</c> - KST: no kitchen has staff any more, so every caller reaches every kitchen. Any other caller falls through to the
/// normal kitchen gates. Both method names are AMS0002 scope gates (R5).
/// </summary>
internal static class KitchenApprovalScope
{
    public static bool IsApprover(ICurrentUser currentUser) => currentUser.HasPermission(KitchenPermissions.Extras.Approve);

    /// <summary>The write gate of approve, reject and the approver's other actions on one kitchen's extra.</summary>
    public static async Task<Result> EnsureKitchenApprovalScopeAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, Guid kitchenId, CancellationToken ct)
    {
        if (!IsApprover(currentUser))
        {
            return await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, kitchenId, ct);
        }

        bool? active = (await db.Database
                .SqlQuery<bool>($"SELECT \"IsActive\" AS \"Value\" FROM kit.\"Kitchens\" WHERE \"Id\" = {kitchenId} FOR SHARE")
                .ToListAsync(ct))
            .Select(a => (bool?)a)
            .FirstOrDefault();
        if (active is null)
        {
            return Result.Failure(KitchenErrors.NotFound);
        }

        return active.Value ? Result.Success() : Result.Failure(KitchenErrors.Inactive);
    }

    /// <summary>The read scope of the extras list and detail: every kitchen for an approver, the caller's kitchens
    /// otherwise.</summary>
    public static IQueryable<ProductionExtra> ApplyKitchenApprovalScope(
        this IQueryable<ProductionExtra> query, IKitchenContext kitchenContext, ICurrentUser currentUser) =>
        query;
}
