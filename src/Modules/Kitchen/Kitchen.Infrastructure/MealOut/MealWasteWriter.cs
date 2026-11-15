using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using SharedKernel;

namespace Kitchen.Infrastructure.MealOut;

/// <summary>
/// KV2-K8 (BRD MB-6..MB-8, MD-9): the ONE writer of meal waste (<c>KMX_</c>). <paramref name="takeFromBatch"/>: the servings are
/// still in the batch (manual waste, the expiry job) - the batch's remaining goes down by a conditional decrement; false: they had
/// already left it (a dispatched distribution's shortfall or its cancelled servings of an expired batch). Either way MB-8 holds:
/// produced = distributed + wasted + remaining. Stages the waste row and the meal-ledger row; the caller saves.
/// </summary>
internal static class MealWasteWriter
{
#pragma warning disable AMS0002 // the caller loaded the batch through its kitchen scope, or is the system expiry job
    public static async Task<Result<MealWaste>> WasteAsync(
        KitchenDbContext db, MealBatch batch, int quantity, MealWasteReason reason, string? notes, Guid? employeeId, Guid? sourceDistributionId,
        bool takeFromBatch, DateTime nowUtc, CancellationToken ct)
    {
        Result<MealWaste> waste = MealWaste.Create(
            await DocumentNumbering.NextAsync(db, "kmx_number_seq", "KMX", 6, ct), batch, quantity, reason, notes, employeeId, sourceDistributionId);
        if (waste.IsFailure)
        {
            return waste;
        }

        if (takeFromBatch)
        {
            if (quantity > batch.RemainingQty)
            {
                return Domain.Errors.MealWasteErrors.InsufficientStock;
            }

            batch.ReduceRemaining(quantity);
        }

        db.MealWaste.Add(waste.Value!);
        if (!takeFromBatch)
        {
            // KV2-RV (18): these servings already left the batch as Distributed at dispatch - that is reversed first, so the
            // ledger reclassifies them as Wasted instead of counting them out twice (Σ ledger = −(produced − remaining)).
            MealLedgerWriter.Record(db, batch.Id, quantity, MealTransactionType.Distributed, nowUtc, nameof(MealWaste), waste.Value!.Id, employeeId)
                .SetLine(batch.ProductionLineId);
        }

        MealLedgerWriter.Record(db, batch.Id, -quantity, MealTransactionType.Wasted, nowUtc, nameof(MealWaste), waste.Value!.Id, employeeId)
            .SetLine(batch.ProductionLineId);
        return waste;
    }
#pragma warning restore AMS0002
}
