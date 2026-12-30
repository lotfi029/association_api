using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Kitchen.Application.Features.Waiting;

/// <summary>Kind 20: the batches of the last weeks that the expiry job (<c>MealExpiryJob</c>) recorded as waste. The job saves a run at
/// once, so one check sees all of it. What a person recorded is not told: they did it.</summary>
internal sealed class MealsWastedWaiting(KitchenDbContext db, TimeProvider time) : IWaitingSource
{
    /// <summary>Long enough for a check to see every run, however long the server was down; after it the record is left out, so that its
    /// matter ends and is deleted in its time.</summary>
    private static readonly TimeSpan AnsweredFor = TimeSpan.FromDays(30);

    private static readonly string[] Told = [KitchenPermissions.MealDistributions.Confirm, KitchenPermissions.MealWaste.Create];

    public IReadOnlyList<int> Kinds => [KitchenKinds.MealsWasted];

    public bool StartsWithHistory => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateTime since = (time.GetUtcNow() - AnsweredFor).UtcDateTime;
        var wasted = await (
            from t in db.MealTransactions.AsNoTracking()
            where t.TransactionType == MealTransactionType.Wasted && t.EmployeeId == null && t.TransactionDate >= since
            join w in db.MealWaste on t.SourceDocumentId equals w.Id
            where w.Reason == MealWasteReason.Expired && w.EmployeeId == null
            join b in db.MealBatches on w.MealBatchId equals b.Id
            join m in db.Meals on b.MealId equals m.Id
            select new { w.Id, BatchId = b.Id, m.NameAr }).ToListAsync(ct);

        // The waste is the record and not the batch: servings that come back to a batch are wasted once more, and that is news.
        return [.. wasted.Select(w => new WaitingRecord(KitchenKinds.MealsWasted, w.Id, w.NameAr, Told) { OpensId = w.BatchId })];
    }
}
