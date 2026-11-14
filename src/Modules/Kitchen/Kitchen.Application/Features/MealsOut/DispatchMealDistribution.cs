using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Contracts;
using Kitchen.Contracts.MealsOut;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.MealsOut;

/// <summary>
/// KV2-K8 (BRD MD-6, MD-7, MB-5, MB-6): dispatch an Approved distribution - every line is allocated FEFO over the kitchen's
/// unexpired batches of its meal (<see cref="MealBatchAllocator"/>, one snapshot shared by every line so two lines never count the
/// same servings twice), or from its override batch (same meal and kitchen, not expired, enough servings). All or nothing: any line
/// short → 409 <c>MealDistribution.InsufficientStock</c> naming the meals. The batches are locked <c>FOR UPDATE</c> (id order) before
/// they are read; each allocation is a conditional decrement, an allocation row and a meal-ledger row.
/// </summary>
internal sealed class DispatchMealDistributionHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<DispatchMealDistributionCommand>
{
    public async Task<Result> HandleAsync(DispatchMealDistributionCommand command, CancellationToken ct = default)
    {
        Result<MealDistribution> loaded = await DistributionLoad.ForWriteAsync(db, kitchenContext, command.Id, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        MealDistribution d = loaded.Value!;
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, d.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        Result dispatched = d.Dispatch(now);
        if (dispatched.IsFailure)
        {
            return dispatched;
        }

        List<MealDistributionLine> lines = await db.MealDistributionLines.Where(l => l.DistributionId == d.Id).OrderBy(l => l.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return MealDistributionErrors.NoItems;
        }

        List<Guid> meals = [.. lines.Select(l => l.MealId).Distinct()];
        List<Guid> candidateIds = await db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.KitchenId == d.KitchenId && meals.Contains(b.MealId) && b.RemainingQty > 0).OrderBy(b => b.Id).Select(b => b.Id).ToListAsync(ct);
        Guid[] lockIds = [.. candidateIds];
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM kit.\"MealBatches\" WHERE \"Id\" = ANY({lockIds}) ORDER BY \"Id\" FOR UPDATE", ct);

        // KZ review: a row the context did not track yet comes back fresh from this query (after the lock); only an instance tracked
        // earlier in the handler can be stale, so only those are reloaded (was one reload per candidate batch).
        HashSet<Guid> trackedBefore = [.. db.ChangeTracker.Entries<MealBatch>().Select(e => e.Entity.Id)];
        List<MealBatch> batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).Where(b => candidateIds.Contains(b.Id)).ToListAsync(ct);
        foreach (MealBatch b in batches.Where(b => trackedBefore.Contains(b.Id)))
        {
            await db.Entry(b).ReloadAsync(ct);
        }

        var remaining = batches.ToDictionary(b => b.Id, b => (decimal)b.RemainingQty);
        List<(MealDistributionLine Line, Guid BatchId, int Qty)> plan = [];
        List<Guid> shortMeals = [];
        foreach (MealDistributionLine line in lines)
        {
            if (line.OverrideBatchId is { } forced)
            {
                MealBatch? b = batches.FirstOrDefault(x => x.Id == forced);
                if (b is null || b.MealId != line.MealId || b.IsExpired(now) || remaining[b.Id] < line.RequestedQty)
                {
                    return MealDistributionErrors.OverrideBatchInvalid;
                }

                remaining[b.Id] -= line.RequestedQty;
                plan.Add((line, b.Id, line.RequestedQty));
                continue;
            }

            List<MealBatchCandidate> candidates = [.. batches.Where(b => b.MealId == line.MealId && remaining[b.Id] > 0)
                .Select(b => new MealBatchCandidate(b.Id, b.UseByUtc, b.ProducedAtUtc, remaining[b.Id]))];
            Result<MealAllocationResult> allocation = MealBatchAllocator.Allocate(candidates, line.RequestedQty, now);
            if (allocation.IsFailure || !allocation.Value!.IsSufficient)
            {
                shortMeals.Add(line.MealId);
                continue;
            }

            foreach (MealAllocationLine a in allocation.Value!.Lines)
            {
                remaining[a.MealBatchId] -= a.Qty;
                plan.Add((line, a.MealBatchId, (int)a.Qty));
            }
        }

        if (shortMeals.Count > 0)
        {
            List<Guid> ids = [.. shortMeals.Distinct()];
            List<string> names = await db.Meals.Where(m => ids.Contains(m.Id)).OrderBy(m => m.NameAr).Select(m => m.NameAr).ToListAsync(ct);
            return MealDistributionErrors.InsufficientStock(names);
        }

        Guid? employee = MealOutReads.Employee(currentUser);
        var byId = batches.ToDictionary(b => b.Id);
        foreach ((MealDistributionLine line, Guid batchId, int qty) in plan)
        {
            MealBatch batch = byId[batchId];
            batch.ReduceRemaining(qty);
            db.MealDistributionAllocations.Add(MealDistributionAllocation.Create(d.Id, line.Id, batchId, qty).Value!);
            MealLedgerWriter.Record(db, batchId, -qty, MealTransactionType.Distributed, now, nameof(MealDistribution), d.Id, employee).SetLine(batch.ProductionLineId);
        }

        foreach (MealDistributionLine line in lines)
        {
            line.SetDispatched(plan.Where(p => p.Line.Id == line.Id).Sum(p => p.Qty));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
