using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.StockEntries;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.StockEntries;

/// <summary>
/// INV2 §2.7: the write gate for a stock entry, one place. The warehouse being moved is the source for an Issue or a
/// Transfer and the target for a Receipt. P4 (old behaviour wins): the purposes whose old documents admitted the kitchen
/// side of a kitchen store (receipts, kitchen issues, kitchen return receipts - routes gated
/// <c>RequireAnyPermission(Inventory.X, Kitchen.Store.Operate)</c>, guard form G5) keep that; every other purpose
/// (distributions, returns, transfers, losses) needs the inventory permission itself (the old G4 routes), checked here
/// because the new routes are shared. A one-step transfer also needs its target at least visible (§2.7).
/// <para>Named <c>EnsureWarehouseWritableAsync</c> so AMS0002 sees the gate in every caller; it calls the real
/// <see cref="WarehouseScopeGuard"/> forms.</para>
/// </summary>
internal static class StockEntryAccess
{
    public static bool KitchenSideAllowed(StockEntryPurpose purpose) =>
        purpose is StockEntryPurpose.Donation or StockEntryPurpose.Purchase or StockEntryPurpose.Kitchen or StockEntryPurpose.KitchenReturn;

    /// <summary>The warehouse whose stock the entry moves at submit.</summary>
    public static Guid MovedWarehouse(StockEntryType type, Guid? source, Guid? target) =>
        type == StockEntryType.Receipt ? target!.Value : source!.Value;

    public static async Task<Result> EnsureWarehouseWritableAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser,
        StockEntryType type, StockEntryPurpose purpose, Guid? source, Guid? target, string permission, CancellationToken ct)
    {
        Guid warehouseId = MovedWarehouse(type, source, target);
        Result gate;
        if (KitchenSideAllowed(purpose))
        {
            gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, warehouseId, permission, ct);
        }
        else
        {
            // Review S2a D-5: scope first (404 for an out-of-scope warehouse), so a 403 never says that an entry exists.
            Result visible = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, warehouseId, ct);
            if (visible.IsFailure)
            {
                return visible;
            }

            if (!currentUser.HasPermission(permission) || !currentUser.HasPermission(WriteOffPermission(purpose, permission)))
            {
                return Result.Failure(StockEntryErrors.InventoryPermissionRequired);
            }

            gate = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, warehouseId, ct);
        }

        if (gate.IsFailure || type != StockEntryType.Transfer || target is not { } targetId)
        {
            return gate;
        }

        Result targetVisible = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, targetId, ct);
        if (targetVisible.IsFailure)
        {
            return targetVisible;
        }

        // Decision S2b-5 (review note): a one-step transfer writes straight into its target; into a kitchen store that is the
        // store's own receive, so the kitchen store's G5 gate (managed-from mode included) applies to the target too.
        bool kitchenStoreOneStep = await db.Warehouses.AnyAsync(w => w.Id == targetId && w.KitchenId != null && !w.RequireReceiving, ct);
        return kitchenStoreOneStep
            ? await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, targetId, permission, ct)
            : Result.Success();
    }

    /// <summary>Review S2a D-3 (decision S2a-4): a Loss or InternalUse issue writes stock off, which needed
    /// <c>Inventory.Adjustments.Create</c>/<c>Confirm</c> before - their successors <c>StockCounts.Create</c>/<c>Submit</c>
    /// are required on top of the stock-entry permission. Other purposes: the permission itself.</summary>
    public static string WriteOffPermission(StockEntryPurpose purpose, string permission) =>
        purpose is StockEntryPurpose.Loss or StockEntryPurpose.InternalUse
            ? permission switch
            {
                InventoryPermissions.StockEntries.Create => InventoryPermissions.StockCounts.Create,
                InventoryPermissions.StockEntries.Submit or InventoryPermissions.StockEntries.Cancel => InventoryPermissions.StockCounts.Submit,
                _ => permission,
            }
            : permission;

    /// <summary>The same gate for an entry already loaded.</summary>
    public static Task<Result> EnsureWarehouseWritableAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, StockEntry entry, string permission, CancellationToken ct) =>
        EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry.EntryType, entry.Purpose, entry.SourceWarehouseId, entry.TargetWarehouseId, permission, ct);

    /// <summary>The receive gate (§2.7): the TARGET must be writable - the old ReceiveTransfer/ReceiveKitchenReturnReceipt
    /// G5 form on the receiving warehouse.</summary>
    public static Task<Result> EnsureReceivingWarehouseWritableAsync(
        InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, StockEntry entry, CancellationToken ct) =>
        WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, entry.TargetWarehouseId!.Value, InventoryPermissions.StockEntries.Receive, ct);
}
