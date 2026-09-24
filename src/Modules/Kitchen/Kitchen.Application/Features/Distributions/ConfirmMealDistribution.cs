using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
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
/// beneficiary through <see cref="IBeneficiaryDirectory"/>, locks the kitchen's own
/// <c>MealBatches</c> (raw SQL <c>FOR UPDATE</c>, in id order - the same real check-then-act shape
/// K7's own Produce needs, for the identical reason: the allocation DECISION reads current
/// <c>RemainingQty</c> before any write happens), FEFO-by-use-by allocates with
/// <see cref="MealBatchAllocator"/> (which already excludes an expired batch - "an expired batch
/// can't be distributed" falls out of that filter, not a separate check here), then conditionally
/// decrements. All-or-nothing across every line, matching K7's own Production shape.</summary>
internal sealed class ConfirmMealDistributionHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider, IBeneficiaryDirectory beneficiaryDirectory)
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
        Guid[] beneficiaryIds = [.. lines.Where(l => l.BeneficiaryId is not null).Select(l => l.BeneficiaryId!.Value).Distinct()];
        if (beneficiaryIds.Length > 0)
        {
            IReadOnlyList<BeneficiaryRef> beneficiaries = await beneficiaryDirectory.GetAsync(beneficiaryIds, ct);
            var byId = beneficiaries.ToDictionary(b => b.Id);
            foreach (Guid beneficiaryId in beneficiaryIds)
            {
                if (!byId.TryGetValue(beneficiaryId, out BeneficiaryRef? beneficiary))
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

        List<MealDistributionAllocation> allocations = [];
        List<Guid> shortMeals = [];

        foreach (MealDistributionLine line in lines)
        {
            List<MealBatchCandidate> candidates =
            [
                .. batchRows.Where(b => b.MealId == line.MealId)
                    .Select(b => new MealBatchCandidate(b.Id, b.UseByUtc, b.ProducedAtUtc, b.RemainingQty)),
            ];

            MealAllocationResult allocation = MealBatchAllocator.Allocate(candidates, line.Qty, now);
            if (!allocation.IsSufficient)
            {
                shortMeals.Add(line.MealId);
                continue;
            }

            foreach (MealAllocationLine allocatedLine in allocation.Lines)
            {
                allocations.Add(MealDistributionAllocation.Create(line.Id, allocatedLine.MealBatchId, (int)allocatedLine.Qty));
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
                // Concurrency backstop: a movement landed in the gap between the FOR UPDATE lock
                // being released (end of the locking query, above) and this decrement.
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
