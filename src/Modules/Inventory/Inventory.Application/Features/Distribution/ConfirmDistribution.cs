using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Contracts.Events;
using Inventory.Domain;
using Inventory.Domain.Batches;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class ConfirmDistributionValidator : AbstractValidator<ConfirmDistributionCommand>
{
    public ConfirmDistributionValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        // INV-FIX-3/M14: matches Distribution.EntitlementOverrideReason's own column length.
        RuleFor(c => c.EntitlementOverrideReason).MaximumLength(500);
    }
}

/// <summary>Inventory.Distributions.Confirm. FR-DST-004's nine gates, all re-verified fresh here
/// against current state (never trusted from when a line was added) - see
/// <see cref="AddDistributionItemHandler"/>'s own doc comment for why. FR-DST-009: one transaction -
/// stock decremented, one <see cref="Domain.Stock.StockTransaction"/> per line, header moved to
/// Confirmed.
/// <para>
/// <b>N9 update:</b> item 8 (proof required) and the entitlement guard's anchor mode now read the
/// real <c>Inventory.RequireDistributionProof</c>/<c>Inventory.NeedPeriodAnchor</c> settings
/// (<see cref="InventorySettingsReader"/>) - N7's own session had no <c>inv.Settings</c> table yet
/// (settings were explicitly N9's own session) and used hardcoded FR-stated defaults instead; this
/// is the session that closes that recorded gap.
/// </para>
/// </summary>
internal sealed class ConfirmDistributionHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider,
    IBeneficiaryDirectory beneficiaryDirectory, IBeneficiaryNeedReader needReader)
    : ICommandHandler<ConfirmDistributionCommand>
{
    public async Task<Result> HandleAsync(ConfirmDistributionCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.Status != DistributionStatus.Draft)
        {
            return Result.Failure(DistributionErrors.NotDraft);
        }

        List<Domain.Distribution.DistributionItem> items = await db.DistributionItems.Where(i => i.DistributionId == distribution.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(DistributionErrors.NoItems);
        }

        // #1 Beneficiary Active. split-sup-ben Phase 4: Beneficiary now lives in its own
        // module/schema - read through IBeneficiaryDirectory rather than a direct
        // db.Beneficiaries query.
        IReadOnlyList<BeneficiaryRef> beneficiaries = await beneficiaryDirectory.GetAsync([distribution.BeneficiaryId], ct);
        BeneficiaryRef? beneficiary = beneficiaries.Count > 0 ? beneficiaries[0] : null;
        if (beneficiary is null)
        {
            return Result.Failure(DistributionErrors.BeneficiaryNotFound);
        }

        if (!beneficiary.IsActive)
        {
            return Result.Failure(DistributionErrors.BeneficiaryInactive);
        }

        // #2 Every Product Active.
        Guid[] productIds = [.. items.Select(i => i.ProductId).Distinct()];
        int activeProductCount = await db.Products.CountAsync(p => productIds.Contains(p.Id) && p.IsActive, ct);
        if (activeProductCount != productIds.Length)
        {
            return Result.Failure(DistributionErrors.ProductInactive);
        }

        // #3 Warehouse Active (scope already checked above).
        Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == distribution.WarehouseId, ct);
        if (warehouse is null || !warehouse.IsActive)
        {
            return Result.Failure(DistributionErrors.WarehouseInactive);
        }

        // #7 Distribution date not in the future.
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (distribution.DistributionDate > today)
        {
            return Result.Failure(DistributionErrors.DateInFuture);
        }

        // #8 Proof of receipt, where required.
        bool requireProof = await InventorySettingsReader.GetBoolAsync(db, SettingKeys.RequireDistributionProof, false, ct);
        if (requireProof && distribution.ProofFileId is null)
        {
            return Result.Failure(DistributionErrors.ProofRequired);
        }

        // INV-FIX-7/R10, split-sup-ben Phase 1/D-SPL-11: lock the distinct needs BEFORE the first
        // tracked load of ANY need - moved up from just before the entitlement guard (B4/C3's
        // original placement). The ownership-check loop right below this ALSO tracked-loads each
        // need via FirstOrDefaultAsync; EF Core's identity map then returns that SAME tracked
        // instance, unrefreshed, to every later read in this method (the reallocation loop's own
        // need lookups included) - so locking any later than here left a window where an
        // UpdateNeed/ChangeNeedStatus commit landing between the ownership check and the OLD lock
        // position would have its change invisible to the entitlement guard, which evaluated stale
        // RequiredQuantity/Status. A Postgres advisory lock, not `SELECT ... FOR UPDATE` against
        // `inv."BeneficiaryNeeds"` directly (INV-FIX-1/B4/C3's original mechanism) - the need row
        // moves to another module's own schema and DbContext from Phase 4 onward, and Inventory
        // must not query another module's tables; `AdvisoryLock.AcquireXactAsync` serialises on the
        // SAME Postgres-wide lock namespace regardless of which DbContext calls it, which is exactly
        // what lets Beneficiaries' own need-mutation handlers (UpdateNeed, Pause, Resume, Complete,
        // Cancel) take the identical lock from their own module and still block a concurrent
        // confirm. Phase 1 lands this swap while the tables are still in `inv`, so the new lock is
        // proven on its own before anything moves.
        Guid[] distinctNeedIds = [.. items.Where(i => i.NeedId is not null).Select(i => i.NeedId!.Value).Distinct()];
        long[] needLockKeys = [.. distinctNeedIds.Select(BeneficiaryNeedLock.KeyFor)];
        if (needLockKeys.Length > 0)
        {
            await AdvisoryLock.AcquireXactAsync(db, needLockKeys, ct);
        }

        // split-sup-ben Phase 4: BeneficiaryNeed now lives in its own module/schema. One batch
        // read through IBeneficiaryNeedReader, right after the lock (not before - C5's own "read
        // after lock" requirement) and reused below by both the ownership-check loop and the
        // entitlement guard - IBeneficiaryNeedReader is AsNoTracking, so unlike the old
        // db.BeneficiaryNeeds identity-map reasoning (R10's own comment above), there is no
        // caching to reason about: nothing can change any of these needs while this transaction
        // holds their locks, so one fresh read serves both loops identically to two independent
        // ones would.
        var needsById = (await needReader.GetAsync(distinctNeedIds, ct)).ToDictionary(n => n.Id);

        // INV-FIX-1/H9/C11: re-check need ownership BEFORE re-allocating or re-verifying stock -
        // UpdateDistributionHeader can change BeneficiaryId after lines (and their NeedId) were
        // added, which previously went completely unchecked at confirm. Every item carrying a
        // NeedId, overridden or not, is covered (the override permission bypasses FEFO, never
        // need ownership).
        foreach (IGrouping<Guid, Domain.Distribution.DistributionItem> needGroup in items.Where(i => i.NeedId is not null).GroupBy(i => i.NeedId!.Value))
        {
            if (!needsById.TryGetValue(needGroup.Key, out NeedSnapshot? need))
            {
                return Result.Failure(DistributionErrors.NeedNotFound);
            }

            if (need.BeneficiaryId != distribution.BeneficiaryId)
            {
                return Result.Failure(DistributionErrors.NeedBeneficiaryMismatch);
            }

            if (needGroup.Any(i => i.ProductId != need.ProductId))
            {
                return Result.Failure(DistributionErrors.NeedProductMismatch);
            }
        }

        // INV-FIX-7/R2: re-run FEFO against CURRENT stock for every non-overridden line, grouped
        // by PRODUCT (not (Product, Need)) - the draft's own batch choices are advisory only;
        // state can drift (another distribution, a header edit, elapsed time) between adding a
        // line and confirming. Grouping by (Product, Need) as INV-FIX-1/H9/C11 originally did
        // allocated each need's own request against the SAME full stock independently, so two
        // needs for the same product could both be handed the same earliest batch and the second
        // decrement would then fail with a false InsufficientStock even though the product's total
        // stock was enough. Allocating once per product and splitting the result back across the
        // original needs (in encounter order, so each need keeps its own exact quantity) is the
        // only way two needs sharing a product don't compete for the same batch twice. An
        // overridden line (Inventory.Batches.OverrideAllocation) is left exactly as the caller
        // chose it - re-running FEFO on it would silently discard that choice - but its own
        // consumption is subtracted from its batch's available quantity before FEFO runs, so the
        // non-overridden lines are never handed stock the override already claimed.
        foreach (IGrouping<Guid, Domain.Distribution.DistributionItem> productGroup in
            items.Where(i => !i.IsBatchOverridden).GroupBy(i => i.ProductId).ToList())
        {
            Guid productId = productGroup.Key;

            // Encounter order preserves which need gets filled first when the FEFO split has to
            // divide a single batch across more than one need.
            List<(Guid? NeedId, decimal Quantity)> needTotals =
                [.. productGroup.GroupBy(i => i.NeedId).Select(g => (NeedId: g.Key, Quantity: g.Sum(i => i.Quantity)))];
            decimal requestedTotal = needTotals.Sum(n => n.Quantity);

            List<BatchAllocationCandidate> candidates = await db.Stock
                .Where(s => s.ProductId == productId && s.WarehouseId == distribution.WarehouseId && s.Quantity > 0)
                .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new BatchAllocationCandidate(b.Id, b.ExpiryDate, DateOnly.FromDateTime(b.CreatedAtUtc), s.Quantity))
                .ToListAsync(ct);

            var overriddenConsumption = items
                .Where(i => i.IsBatchOverridden && i.ProductId == productId)
                .GroupBy(i => i.BatchId)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));

            List<BatchAllocationCandidate> adjustedCandidates =
                [.. candidates.Select(c => overriddenConsumption.TryGetValue(c.BatchId, out decimal consumed)
                    ? c with { AvailableQuantity = c.AvailableQuantity - consumed }
                    : c)];

            AllocationResult allocation = BatchAllocator.Allocate(adjustedCandidates, requestedTotal, distribution.DistributionDate);
            if (!allocation.IsSufficient)
            {
                return Result.Failure(DistributionErrors.InsufficientStockForReallocation(productId, allocation.ShortfallQuantity));
            }

            // Split the allocation's own FEFO-ordered lines back across the original needs,
            // filling each need's total in encounter order - a single allocated batch line can
            // still be divided across more than one need's rows here.
            List<(Guid BatchId, decimal Remaining)> pool = [.. allocation.Lines.Select(l => (l.BatchId, l.Quantity))];
            int poolIndex = 0;
            List<Domain.Distribution.DistributionItem> reallocated = [];
            foreach ((Guid? needId, decimal neededQuantity) in needTotals)
            {
                decimal remaining = neededQuantity;
                while (remaining > 0)
                {
                    while (poolIndex < pool.Count && pool[poolIndex].Remaining <= 0)
                    {
                        poolIndex++;
                    }

                    (Guid batchId, decimal available) = pool[poolIndex];
                    decimal take = Math.Min(available, remaining);
                    reallocated.Add(Domain.Distribution.DistributionItem.Create(distribution.Id, productId, batchId, take, needId));
                    pool[poolIndex] = (batchId, available - take);
                    remaining -= take;
                }
            }

            db.DistributionItems.RemoveRange(productGroup);
            db.DistributionItems.AddRange(reallocated);

            items.RemoveAll(i => productGroup.Contains(i));
            items.AddRange(reallocated);
        }

        // #4/#5: sufficient stock and no expired batch, re-verified fresh, aggregated per
        // (ProductId, BatchId) rather than per line (INV-FIX-7/R2) - more than one line can now
        // draw from the same batch (an overridden line alongside a reallocated one, or two needs
        // whose FEFO split shared a batch), and checking each line against available stock in
        // isolation could let two lines that individually fit but together exceed it pass
        // silently.
        foreach (IGrouping<(Guid ProductId, Guid BatchId), Domain.Distribution.DistributionItem> batchGroup in
            items.GroupBy(i => (i.ProductId, i.BatchId)))
        {
            ProductBatch? batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == batchGroup.Key.BatchId, ct);
            if (batch is null)
            {
                return Result.Failure(DistributionErrors.BatchNotFound);
            }

            if (batch.ExpiryDate is { } expiry && expiry < distribution.DistributionDate)
            {
                return Result.Failure(DistributionErrors.BatchExpired);
            }

            decimal available = await db.Stock
                .Where(s => s.ProductId == batchGroup.Key.ProductId && s.WarehouseId == distribution.WarehouseId && s.BatchId == batchGroup.Key.BatchId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            decimal requested = batchGroup.Sum(i => i.Quantity);
            if (available < requested)
            {
                return Result.Failure(DistributionErrors.InsufficientStock);
            }
        }

        // #9 Entitlement guard, aggregated per Need across this distribution's own lines.
        NeedPeriodAnchor anchorMode = await InventorySettingsReader.GetEnumAsync(db, SettingKeys.NeedPeriodAnchor, NeedPeriodAnchor.Calendar, ct);
        bool overrideExercised = false;

        // INV-FIX-3/B6/D3: one DistributionEntitlementOverridden event per (Product, Need) group
        // whose guard was actually bypassed - a multi-need distribution can override some groups
        // and not others, so this is populated inside the loop below, never assumed from
        // overrideExercised alone.
        List<DistributionEntitlementOverridden> overriddenEvents = [];

        // INV-FIX-7/R10: the lock itself now runs much earlier - see the comment at this method's
        // own first need read, right after the proof-of-receipt check. split-sup-ben Phase 4:
        // reuses the SAME needsById batch the ownership-check loop above already read (see that
        // loop's own comment for why a second, independent read is not needed for freshness).
        foreach (IGrouping<Guid, Domain.Distribution.DistributionItem> group in items.Where(i => i.NeedId is not null).GroupBy(i => i.NeedId!.Value))
        {
            if (!needsById.TryGetValue(group.Key, out NeedSnapshot? need))
            {
                return Result.Failure(DistributionErrors.NeedNotFound);
            }

            // NeedSnapshot carries Frequency/Status as strings (the contract's own shape - see
            // IBeneficiaryNeedReader's doc comment) - parsed back into Inventory's own internal
            // NeedFrequency/NeedStatus enum copies (unchanged, still used solely by
            // NeedDueEvaluator's own signature, D-SPL-10). A parse failure means the contract has
            // drifted from what Beneficiaries actually stores - not a user error.
            if (!EnumInput.TryParseDefined(need.Frequency, out NeedFrequency frequency))
            {
                throw new InvalidOperationException($"NeedSnapshot.Frequency '{need.Frequency}' is not a valid NeedFrequency - contract drift.");
            }

            if (!EnumInput.TryParseDefined(need.Status, out NeedStatus status))
            {
                throw new InvalidOperationException($"NeedSnapshot.Status '{need.Status}' is not a valid NeedStatus - contract drift.");
            }

            List<ConfirmedDistributionRecord> history = await db.DistributionItems
                .Where(i => i.NeedId == need.Id)
                .Join(db.Distributions.Where(d => d.Status == DistributionStatus.Confirmed), i => i.DistributionId, d => d.Id, (i, d) => new { d.DistributionDate, i.Quantity })
                .Select(x => new ConfirmedDistributionRecord(x.DistributionDate, x.Quantity))
                .ToListAsync(ct);

            NeedDueResult? due = NeedDueEvaluator.Evaluate(
                frequency, need.StartDate, need.EndDate, need.RequiredQuantity, status,
                anchorMode, distribution.DistributionDate, history);

            decimal remaining = due?.Remaining ?? 0;
            decimal requested = group.Sum(i => i.Quantity);

            if (requested > remaining)
            {
                // INV-FIX-3/M14: three distinct failure shapes, not one collapsed
                // EntitlementExceeded - a caller who supplied a reason clearly tried to override
                // and is told SPECIFICALLY that they lack the permission, never just "exceeded";
                // a caller who holds the permission but forgot the reason is told to supply one;
                // only a caller with neither a reason nor an override intention sees the plain
                // "exceeded, N remaining" rejection.
                bool reasonGiven = !string.IsNullOrWhiteSpace(command.EntitlementOverrideReason);
                bool hasOverridePermission = currentUser.HasPermission(InventoryPermissions.Distributions.OverrideEntitlement);

                if (!hasOverridePermission)
                {
                    return Result.Failure(reasonGiven
                        ? DistributionErrors.OverrideEntitlementNotPermitted
                        : DistributionErrors.EntitlementExceeded(remaining));
                }

                if (!reasonGiven)
                {
                    return Result.Failure(DistributionErrors.OverrideReasonRequired);
                }

                overrideExercised = true;
                overriddenEvents.Add(new DistributionEntitlementOverridden(
                    Guid.CreateVersion7(), timeProvider.GetUtcNow(), distribution.Id, distribution.BeneficiaryId, need.Id,
                    requested, remaining, Guid.Parse(currentUser.UserId!)));
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (Domain.Distribution.DistributionItem item in items)
        {
            bool decremented = await StockEngine.TryDecrementAsync(db, item.ProductId, distribution.WarehouseId, item.BatchId, item.Quantity, ct);
            if (!decremented)
            {
                return Result.Failure(DistributionErrors.InsufficientStock);
            }

            StockTransactionWriter.Record(
                db, item.ProductId, distribution.WarehouseId, item.BatchId, -item.Quantity, StockTransactionType.Distribution,
                now, nameof(Domain.Distribution.Distribution), distribution.Id, employeeId);
        }

        distribution.Confirm(overrideExercised ? command.EntitlementOverrideReason : null);

        // INV-FIX-3/B6/D3: same transaction as the confirm itself.
        foreach (DistributionEntitlementOverridden overridden in overriddenEvents)
        {
            db.Outbox().Enqueue(overridden);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
