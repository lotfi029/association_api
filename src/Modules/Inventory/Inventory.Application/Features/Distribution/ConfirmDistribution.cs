using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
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
internal sealed class ConfirmDistributionHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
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

        // #1 Beneficiary Active.
        Beneficiary? beneficiary = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == distribution.BeneficiaryId, ct);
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
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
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

        // INV-FIX-1/H9/C11: re-check need ownership BEFORE re-allocating or re-verifying stock -
        // UpdateDistributionHeader can change BeneficiaryId after lines (and their NeedId) were
        // added, which previously went completely unchecked at confirm. Every item carrying a
        // NeedId, overridden or not, is covered (the override permission bypasses FEFO, never
        // need ownership).
        foreach (IGrouping<Guid, Domain.Distribution.DistributionItem> needGroup in items.Where(i => i.NeedId is not null).GroupBy(i => i.NeedId!.Value))
        {
            BeneficiaryNeed? need = await db.BeneficiaryNeeds.FirstOrDefaultAsync(n => n.Id == needGroup.Key, ct);
            if (need is null)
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

        // INV-FIX-1/H9/C11: re-run FEFO against CURRENT stock for every non-overridden line,
        // grouped by (Product, Need) - the draft's own batch choices are advisory only; state can
        // drift (another distribution, a header edit, elapsed time) between adding a line and
        // confirming. An overridden line (Inventory.Batches.OverrideAllocation) is left exactly
        // as the caller chose it - re-running FEFO on it would silently discard that choice. The
        // total requested per group must still equal the draft's; a shortfall fails closed rather
        // than confirming a smaller quantity than the caller asked for.
        foreach (IGrouping<(Guid ProductId, Guid? NeedId), Domain.Distribution.DistributionItem> group in
            items.Where(i => !i.IsBatchOverridden).GroupBy(i => (i.ProductId, i.NeedId)).ToList())
        {
            decimal requestedTotal = group.Sum(i => i.Quantity);

            List<BatchAllocationCandidate> candidates = await db.Stock
                .Where(s => s.ProductId == group.Key.ProductId && s.WarehouseId == distribution.WarehouseId && s.Quantity > 0)
                .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new BatchAllocationCandidate(b.Id, b.ExpiryDate, DateOnly.FromDateTime(b.CreatedAtUtc), s.Quantity))
                .ToListAsync(ct);

            AllocationResult allocation = BatchAllocator.Allocate(candidates, requestedTotal, distribution.DistributionDate);
            if (!allocation.IsSufficient)
            {
                return Result.Failure(DistributionErrors.InsufficientStockForReallocation(group.Key.ProductId, allocation.ShortfallQuantity));
            }

            db.DistributionItems.RemoveRange(group);
            List<Domain.Distribution.DistributionItem> reallocated =
                [.. allocation.Lines.Select(line => Domain.Distribution.DistributionItem.Create(distribution.Id, group.Key.ProductId, line.BatchId, line.Quantity, group.Key.NeedId))];
            db.DistributionItems.AddRange(reallocated);

            items.RemoveAll(i => group.Contains(i));
            items.AddRange(reallocated);
        }

        // #4/#5: sufficient stock and no expired batch, re-verified fresh per line. Every
        // non-overridden line was just re-derived from currently valid, unexpired, in-stock
        // batches above, so this loop is now a real check only for an overridden line - kept
        // unconditional rather than branching on IsBatchOverridden, since re-checking an
        // already-valid line is harmless.
        foreach (Domain.Distribution.DistributionItem item in items)
        {
            ProductBatch? batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == item.BatchId, ct);
            if (batch is null)
            {
                return Result.Failure(DistributionErrors.BatchNotFound);
            }

            if (batch.ExpiryDate is { } expiry && expiry < distribution.DistributionDate)
            {
                return Result.Failure(DistributionErrors.BatchExpired);
            }

            decimal available = await db.Stock
                .Where(s => s.ProductId == item.ProductId && s.WarehouseId == distribution.WarehouseId && s.BatchId == item.BatchId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            if (available < item.Quantity)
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

        // B4/C3: lock the distinct need rows, in id order, BEFORE reading either the need itself
        // or its confirmed history. Without this, two concurrent confirms against the same need
        // both read under READ COMMITTED with nothing written to the need row - both see the same
        // "remaining" and both succeed, oversubscribing the entitlement. FOR UPDATE inside this
        // command's own ambient transaction (DomainEventDispatchDecorator) blocks a second
        // confirm until the first commits or rolls back; id order (not distribution-line order)
        // avoids a deadlock between two confirms that each touch an overlapping, differently-
        // ordered set of needs.
        Guid[] needIds = [.. items.Where(i => i.NeedId is not null).Select(i => i.NeedId!.Value).Distinct().OrderBy(id => id)];
        if (needIds.Length > 0)
        {
            await db.Database
                .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"BeneficiaryNeeds\" WHERE \"Id\" = ANY({needIds}) ORDER BY \"Id\" FOR UPDATE")
                .ToListAsync(ct);
        }

        foreach (IGrouping<Guid, Domain.Distribution.DistributionItem> group in items.Where(i => i.NeedId is not null).GroupBy(i => i.NeedId!.Value))
        {
            BeneficiaryNeed? need = await db.BeneficiaryNeeds.FirstOrDefaultAsync(n => n.Id == group.Key, ct);
            if (need is null)
            {
                return Result.Failure(DistributionErrors.NeedNotFound);
            }

            List<ConfirmedDistributionRecord> history = await db.DistributionItems
                .Where(i => i.NeedId == need.Id)
                .Join(db.Distributions.Where(d => d.Status == DistributionStatus.Confirmed), i => i.DistributionId, d => d.Id, (i, d) => new { d.DistributionDate, i.Quantity })
                .Select(x => new ConfirmedDistributionRecord(x.DistributionDate, x.Quantity))
                .ToListAsync(ct);

            NeedDueResult? due = NeedDueEvaluator.Evaluate(
                need.Frequency, need.StartDate, need.EndDate, need.RequiredQuantity, need.Status,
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
