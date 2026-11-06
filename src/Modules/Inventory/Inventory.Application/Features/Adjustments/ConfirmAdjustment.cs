using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Inventory.Domain;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Adjustments;

internal sealed class ConfirmAdjustmentValidator : AbstractValidator<ConfirmAdjustmentCommand>
{
    public ConfirmAdjustmentValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Adjustments.Confirm. FR-ADJ-003: where the adjustment's own total absolute
/// difference exceeds the real <c>Inventory.AdjustmentApprovalThreshold</c> setting, the creating
/// user cannot confirm it themselves. N9 update: reads the live setting via
/// <see cref="InventorySettingsReader"/> - N8's own session hardcoded this to its FR-stated
/// default (0, "off") since no <c>inv.Settings</c> table existed yet.
/// <para>
/// <b>INV-FIX-7/R1:</b> a threshold of exactly <c>0</c> means the gate is OFF, matching the
/// seeded setting's own description ("0 = off", <see cref="Inventory.Infrastructure.Seeding.InventorySettingsSeeder"/>)
/// and the owner's approved M13 requirement - <c>needsSecondConfirmer</c> requires BOTH a nonzero
/// threshold AND exceeding it. INV-FIX-1/INV-FIX-5 previously read the bare comparison as "any
/// nonzero difference needs a second confirmer even at threshold 0", which reversed the approved
/// requirement without asking; that reading is retired as of this fix.
/// </para>
/// </summary>
internal sealed class ConfirmAdjustmentHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ConfirmAdjustmentCommand>
{
    public async Task<Result> HandleAsync(ConfirmAdjustmentCommand command, CancellationToken ct = default)
    {
        StockAdjustment? adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == command.Id, ct);
        if (adjustment is null)
        {
            return Result.Failure(AdjustmentErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, adjustment.WarehouseId, InventoryPermissions.Adjustments.Confirm, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (adjustment.Status != AdjustmentStatus.Draft)
        {
            return Result.Failure(AdjustmentErrors.NotDraft);
        }

        List<StockAdjustmentItem> items = await db.StockAdjustmentItems.Where(i => i.AdjustmentId == adjustment.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(AdjustmentErrors.NoItems);
        }

        // LR-FIX-1 (D12): a line added before the product became lendable is refused here too.
        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        // INV-FIX-1/B5: a defensive re-check, not the primary guard (AddAdjustmentItemHandler's
        // own check is that) - two concurrent AddAdjustmentItem calls for the same (product,
        // batch) could otherwise both pass that check before either commits.
        IGrouping<(Guid ProductId, Guid? BatchId), StockAdjustmentItem>? duplicateGroup = items
            .GroupBy(i => (i.ProductId, i.BatchId))
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicateGroup is not null)
        {
            return Result.Failure(AdjustmentErrors.DuplicateLine(duplicateGroup.Key.ProductId, duplicateGroup.Key.BatchId));
        }

        var confirmingEmployeeId = Guid.Parse(currentUser.UserId!);
        decimal threshold = await InventorySettingsReader.GetDecimalAsync(db, SettingKeys.AdjustmentApprovalThreshold, 0m, ct);
        decimal totalAbsoluteDifference = items.Sum(i => Math.Abs(i.CountedQuantity - i.SystemQuantity));
        bool needsSecondConfirmer = threshold > 0 && totalAbsoluteDifference > threshold;
        if (needsSecondConfirmer && adjustment.CreatedByEmployeeId == confirmingEmployeeId)
        {
            return Result.Failure(AdjustmentErrors.CannotConfirmOwnAdjustment);
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        // INV-FIX-1/B5: TryApplyCountAsync is a single atomic compare-and-set for a TRACKED
        // product's line - it applies CountedQuantity ONLY if the row's current quantity still
        // equals the line's own SystemQuantity snapshot. Previously this loop moved stock by a
        // raw (Counted - System) delta with no check that stock still equalled System, so a
        // stale snapshot (another confirmed document moved the same batch after this line was
        // added) applied its stale delta on top of the NEW quantity rather than being rejected.
        // Checked for every line, including a zero-difference one - a snapshot that no longer
        // matches reality is stale regardless of what the count itself says.
        //
        // INV-FIX-2/C5(b): an UNTRACKED product's line (BatchId null) counts the whole product,
        // summed across every one of its own implicit batches - ApplyUntrackedProductCountAsync
        // below does the equivalent compare-and-set at that granularity instead.
        foreach (StockAdjustmentItem item in items)
        {
            if (item.BatchId is { } trackedBatchId)
            {
                bool applied = await StockEngine.TryApplyCountAsync(
                    db, item.ProductId, adjustment.WarehouseId, trackedBatchId, item.SystemQuantity, item.CountedQuantity, ct);
                if (!applied)
                {
                    return Result.Failure(AdjustmentErrors.StockChangedSinceCount(item.ProductId));
                }

                decimal difference = item.CountedQuantity - item.SystemQuantity;
                if (difference == 0)
                {
                    continue;
                }

                StockTransactionWriter.Record(
                    db, item.ProductId, adjustment.WarehouseId, trackedBatchId, difference, StockTransactionType.Adjustment,
                    now, nameof(StockAdjustment), adjustment.Id, confirmingEmployeeId);
            }
            else
            {
                Result untracked = await ApplyUntrackedProductCountAsync(db, item, adjustment, now, confirmingEmployeeId, ct);
                if (untracked.IsFailure)
                {
                    return untracked;
                }
            }
        }

        Result confirmResult = adjustment.Confirm(confirmingEmployeeId);
        if (confirmResult.IsFailure)
        {
            return confirmResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>INV-FIX-2/C5(b). An untracked product's line counts the PRODUCT, not one batch -
    /// this is the product-level analogue of <see cref="StockEngine.TryApplyCountAsync"/>,
    /// spread across however many implicit batches the product currently has in this warehouse
    /// (D1's own per-supplier/unit-value split).
    /// <list type="bullet">
    /// <item>Locks every one of the product's own implicit-batch <c>Stock</c> rows in this
    /// warehouse (<c>FOR UPDATE</c>, raw SQL - <c>Stock</c> carries no <c>xmin</c> of its own to
    /// compare-and-set against the way a single-batch line can) before comparing their SUM to the
    /// line's own <c>SystemQuantity</c> snapshot - staleness is checked at the SAME granularity
    /// the count was taken at.</item>
    /// <item>A decrease is taken from the implicit batches oldest-first (by
    /// <c>ProductBatch.CreatedAtUtc</c>, the same tie-break <see cref="BuildingBlocks.Allocation.BatchAllocator"/>
    /// uses) until covered - it can span more than one batch.</item>
    /// <item>An increase goes entirely into the ONE unattributed implicit batch (<c>SupplierId</c>
    /// and <c>UnitValue</c> both null) - a physical count finding MORE than the system expected
    /// has no donor or value to attribute it to.</item>
    /// <item>One <see cref="Domain.Stock.StockTransaction"/> row per batch actually
    /// touched.</item>
    /// </list>
    /// <para>
    /// <b>AMS0002-exempt (INV-FIX-2):</b> <paramref name="adjustment"/>'s own warehouse was
    /// already scope-checked by <see cref="HandleAsync"/>, the only caller, before this method
    /// ever runs - the same relationship <c>StockEngine</c>'s own engine primitives have to their
    /// callers. A handler-class suppression (this method lives on
    /// <see cref="ConfirmAdjustmentHandler"/> itself), not a non-handler-helper one.
    /// </para>
    /// </summary>
#pragma warning disable AMS0002 // warehouse already scope-checked by HandleAsync, the only caller - see doc comment
    private static async Task<Result> ApplyUntrackedProductCountAsync(
        InventoryDbContext db, StockAdjustmentItem item, StockAdjustment adjustment, DateTime now, Guid confirmingEmployeeId, CancellationToken ct)
    {
        List<Guid> lockedBatchIds = await db.Database
            .SqlQuery<Guid>(
                $"""
                SELECT s."BatchId" AS "Value"
                FROM inv."Stock" s
                JOIN inv."ProductBatches" b ON b."Id" = s."BatchId"
                WHERE s."ProductId" = {item.ProductId} AND s."WarehouseId" = {adjustment.WarehouseId} AND b."BatchNumber" = {ProductBatch.UntrackedBatchNumber}
                ORDER BY s."BatchId"
                FOR UPDATE OF s
                """)
            .ToListAsync(ct);

        // INV-FIX-2/C5(b): materialize the raw joined shape first, then project to a tuple in
        // memory - EF Core translates a tuple-returning Select into a Postgres composite ROW
        // type, which Npgsql cannot read back without EnableRecordsAsTuples (a real 500, found
        // only by calling the endpoint, the exact class of bug H17/N9's own CLAUDE.md entries
        // already warn about: a clean build proves nothing about whether the query executes).
        List<(Guid BatchId, decimal Quantity, DateTime CreatedAtUtc)> batchStocks;
        if (lockedBatchIds.Count == 0)
        {
            batchStocks = [];
        }
        else
        {
            var rows = await db.Stock
                .Where(s => s.ProductId == item.ProductId && s.WarehouseId == adjustment.WarehouseId && lockedBatchIds.Contains(s.BatchId))
                .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new { s.BatchId, s.Quantity, b.CreatedAtUtc })
                .OrderBy(x => x.CreatedAtUtc)
                .ToListAsync(ct);

            batchStocks = [.. rows.Select(x => (x.BatchId, x.Quantity, x.CreatedAtUtc))];
        }

        decimal currentSum = batchStocks.Sum(x => x.Quantity);
        if (currentSum != item.SystemQuantity)
        {
            return Result.Failure(AdjustmentErrors.StockChangedSinceCount(item.ProductId));
        }

        decimal difference = item.CountedQuantity - item.SystemQuantity;
        if (difference == 0)
        {
            return Result.Success();
        }

        if (difference < 0)
        {
            decimal remaining = -difference;
            foreach ((Guid batchId, decimal quantity, _) in batchStocks)
            {
                if (remaining <= 0)
                {
                    break;
                }

                decimal take = Math.Min(quantity, remaining);
                if (take <= 0)
                {
                    continue;
                }

                bool decremented = await StockEngine.TryDecrementAsync(db, item.ProductId, adjustment.WarehouseId, batchId, take, ct);
                if (!decremented)
                {
                    // Locked FOR UPDATE above and re-summed since - this should not be reachable.
                    // Fails closed rather than silently under-applying the count.
                    return Result.Failure(AdjustmentErrors.StockChangedSinceCount(item.ProductId));
                }

                StockTransactionWriter.Record(
                    db, item.ProductId, adjustment.WarehouseId, batchId, -take, StockTransactionType.Adjustment,
                    now, nameof(StockAdjustment), adjustment.Id, confirmingEmployeeId);

                remaining -= take;
            }
        }
        else
        {
            ProductBatch unattributed = await BatchResolver.GetOrCreateImplicitBatchAsync(db, item.ProductId, supplierId: null, unitValue: null, ct);
            await StockEngine.IncrementAsync(db, item.ProductId, adjustment.WarehouseId, unattributed.Id, difference, ct);
            StockTransactionWriter.Record(
                db, item.ProductId, adjustment.WarehouseId, unattributed.Id, difference, StockTransactionType.Adjustment,
                now, nameof(StockAdjustment), adjustment.Id, confirmingEmployeeId);
        }

        return Result.Success();
    }
#pragma warning restore AMS0002
}
