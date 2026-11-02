using System.Diagnostics;
using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Distributions;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Distributions;

internal sealed class ConfirmMealDistributionValidator : AbstractValidator<ConfirmMealDistributionCommand>
{
    public ConfirmMealDistributionValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MealDistributions.Confirm. Checks every Beneficiaries-mode line's own
/// beneficiary through <see cref="IFamilyDirectory"/>, locks the kitchen's own
/// <c>MealBatches</c> (raw SQL <c>FOR UPDATE</c>, in id order - the same real check-then-act shape
/// K7's own Produce needs, for the identical reason: the allocation DECISION reads current
/// <c>RemainingQty</c> before any write happens - held for the whole ambient transaction
/// (<c>DomainEventDispatchDecorator</c>), never released mid-handler), FEFO-by-use-by allocates
/// with <see cref="MealBatchAllocator"/> (which already excludes an expired batch - "an expired
/// batch can't be distributed" falls out of that filter, not a separate check here), then
/// conditionally decrements. All-or-nothing across every line, matching K7's own Production shape.
/// <para>
/// <b>KFIX-1/F1:</b> every line's own candidate list is built from a single mutable
/// <c>remaining</c> dictionary, decremented in memory after each line allocates and BEFORE the
/// next line is allocated - <c>batchRows</c> itself (the one-time snapshot from the query above)
/// stays untouched as the source of each batch's identity/use-by/produced-at, only its
/// <c>RemainingQty</c> is ever stale. Without this, two lines sharing a meal both saw the same
/// unmodified snapshot and could be allocated against the same units, which the real conditional
/// decrement then caught as a false <c>InsufficientStock</c> even when total stock across the
/// meal's batches was enough - not a hole nothing guarded, but a wrong DECISION the guard
/// correctly rejected.
/// </para>
/// </summary>
internal sealed class ConfirmMealDistributionHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider, IFamilyDirectory beneficiaryDirectory)
    : ICommandHandler<ConfirmMealDistributionCommand>
{
    public async Task<Result> HandleAsync(ConfirmMealDistributionCommand command, CancellationToken ct = default)
    {
        MealDistribution? distribution = await db.MealDistributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(MealDistributionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, distribution.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.Status != DocumentStatus.Draft)
        {
            return Result.Failure(MealDistributionErrors.NotDraft);
        }

        List<MealDistributionLine> lines = await db.MealDistributionLines.Where(l => l.DistributionId == distribution.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return Result.Failure(MealDistributionErrors.NoItems);
        }

        // #1 Beneficiaries active, re-verified fresh (Beneficiaries mode only).
        Guid[] beneficiaryIds = [.. lines.Where(l => l.FamilyId is not null).Select(l => l.FamilyId!.Value).Distinct()];
        if (beneficiaryIds.Length > 0)
        {
            IReadOnlyList<FamilyRef> beneficiaries = await beneficiaryDirectory.GetAsync(beneficiaryIds, ct);
            var byId = beneficiaries.ToDictionary(b => b.Id);
            foreach (Guid beneficiaryId in beneficiaryIds)
            {
                if (!byId.TryGetValue(beneficiaryId, out FamilyRef? beneficiary))
                {
                    return Result.Failure(MealDistributionErrors.BeneficiaryNotFound);
                }

                if (!beneficiary.IsActive)
                {
                    return Result.Failure(MealDistributionErrors.BeneficiaryInactive);
                }
            }
        }

        Guid[] mealIds = [.. lines.Select(l => l.MealId).Distinct()];
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        // #2 lock the kitchen's own MealBatches, in id order.
        await db.Database
            .SqlQuery<Guid>(
                $"""
                SELECT "Id" AS "Value" FROM kit."MealBatches"
                WHERE "KitchenId" = {distribution.KitchenId} AND "MealId" = ANY({mealIds})
                ORDER BY "Id"
                FOR UPDATE
                """)
            .ToListAsync(ct);

        var batchRows = await db.MealBatches
            .Where(b => b.KitchenId == distribution.KitchenId && mealIds.Contains(b.MealId) && b.RemainingQty > 0)
            .Select(b => new { b.Id, b.MealId, b.UseByUtc, b.ProducedAtUtc, b.RemainingQty })
            .ToListAsync(ct);

        // KFIX-1/F1: one mutable working copy of each batch's own remaining quantity, decremented
        // in memory after every line allocates - never re-read b.RemainingQty directly below this
        // point. Floored per F5's own defence against a fractional RemainingQty reaching here from
        // a prior manual-waste bug (see MealWasteErrors.QuantityMustBeWhole).
        var remaining = batchRows.ToDictionary(b => b.Id, b => Math.Floor(b.RemainingQty));

        List<MealDistributionAllocation> allocations = [];
        List<Guid> shortMeals = [];

        foreach (MealDistributionLine line in lines)
        {
            List<MealBatchCandidate> candidates =
            [
                .. batchRows.Where(b => b.MealId == line.MealId && remaining[b.Id] > 0)
                    .Select(b => new MealBatchCandidate(b.Id, b.UseByUtc, b.ProducedAtUtc, remaining[b.Id])),
            ];

            Result<MealAllocationResult> allocated = MealBatchAllocator.Allocate(candidates, line.Qty, now);
            if (allocated.IsFailure)
            {
                return allocated.Error;
            }

            MealAllocationResult allocation = allocated.Value!;
            if (!allocation.IsSufficient)
            {
                shortMeals.Add(line.MealId);
                continue;
            }

            foreach (MealAllocationLine allocatedLine in allocation.Lines)
            {
                Debug.Assert(allocatedLine.Qty == Math.Floor(allocatedLine.Qty), "Allocated quantity must be whole - candidates are built from a floored remaining dictionary.");
                Result<MealDistributionAllocation> allocationRow = MealDistributionAllocation.Create(line.Id, allocatedLine.MealBatchId, decimal.ToInt32(allocatedLine.Qty));
                if (allocationRow.IsFailure)
                {
                    return allocationRow.Error;
                }

                allocations.Add(allocationRow.Value!);
                remaining[allocatedLine.MealBatchId] -= allocatedLine.Qty;
            }
        }

        if (shortMeals.Count > 0)
        {
            return Result.Failure(MealDistributionErrors.InsufficientStock(shortMeals));
        }

        var employeeId = Guid.Parse(currentUser.UserId!);

        foreach (MealDistributionAllocation allocation in allocations)
        {
            bool decremented = await MealStockEngine.TryDecrementAsync(db, allocation.MealBatchId, allocation.Qty, ct);
            if (!decremented)
            {
                // Backstop, not a hole: the FOR UPDATE lock above is held for this whole
                // transaction (DomainEventDispatchDecorator), so nothing else can move this row
                // concurrently while this handler runs. This conditional decrement guards a
                // different, still-real case - the in-memory `remaining` dictionary and the actual
                // database row disagreeing for some other reason (e.g. a bug in the allocation
                // logic above) - and fails the whole command closed rather than applying a partial
                // distribution if it ever fires.
                Guid concurrentMealId = lines.First(l => l.Id == allocation.LineId).MealId;
                return Result.Failure(MealDistributionErrors.InsufficientStock([concurrentMealId]));
            }

            db.MealDistributionAllocations.Add(allocation);
            MealLedgerWriter.Record(db, allocation.MealBatchId, -allocation.Qty, MealTransactionType.Distributed, now, nameof(MealDistribution), distribution.Id, employeeId);
        }

        distribution.Confirm();

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
