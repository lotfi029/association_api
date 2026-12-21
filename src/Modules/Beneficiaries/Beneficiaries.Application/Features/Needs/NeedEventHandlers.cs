using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Events;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>NWF (04 "Integration events"): the needs a document finished or undid, loaded under the 06 lock order - the
/// families' keys, then the needs' keys (two calls: <c>AcquireXactAsync</c> sorts what it gets) - then read tracked. Lives in
/// Application beside the lending handlers because it recomputes the family figures (<see cref="FamilyTotalsService"/>);
/// the module scans this assembly too (<c>BeneficiariesModule</c>).</summary>
internal static class NeedEventBatch
{
    public static async Task<List<Need>> LoadAsync(BeneficiariesDbContext db, ILogger logger, IReadOnlyList<Guid> needIds, CancellationToken ct)
    {
        Dictionary<Guid, Guid> before = await FamiliesAsync(db, needIds, ct);
        if (before.Count == 0)
        {
            return [];
        }

        await AdvisoryLock.AcquireXactAsync(db, [.. before.Values.Distinct().Select(FamilyLinkLock.KeyFor)], ct);
        Dictionary<Guid, Guid> locked = await FamiliesAsync(db, needIds, ct);
        Guid[] moved = [.. before.Where(p => locked.TryGetValue(p.Key, out Guid now) && now != p.Value).Select(p => p.Key)];
        if (moved.Length > 0)
        {
            // A merge or move took a need to a family whose key we don't hold; taking it now would break the order.
            logger.LogInformation("NWF: need(s) {NeedIds} moved to another family while loading - the event is retried", moved);
            throw new NeedMovedRetryException(moved);
        }

        await AdvisoryLock.AcquireXactAsync(db, NeedLocks.Keys(needIds), ct);
        return await db.Needs.Where(n => needIds.Contains(n.Id)).ToListAsync(ct);
    }

    private static Task<Dictionary<Guid, Guid>> FamiliesAsync(BeneficiariesDbContext db, IReadOnlyList<Guid> needIds, CancellationToken ct) =>
        db.Needs.AsNoTracking().Where(n => needIds.Contains(n.Id)).ToDictionaryAsync(n => n.Id, n => n.FamilyId, ct);

    /// <summary>Applies <see cref="NeedEventChange.Change"/> to each need, logs and skips the ones it refuses (never throws for a
    /// business reason: the outbox would retry forever; the one throw is <see cref="NeedMovedRetryException"/>), runs <see cref="NeedEventChange.AfterChange"/> on the changed needs, saves, then recomputes the touched
    /// families' figures (Q3: the open count and finance amount; D28: the expense total).</summary>
    public static async Task ApplyAsync(BeneficiariesDbContext db, ILogger logger, NeedEventChange e, CancellationToken ct)
    {
        IReadOnlyList<Guid> needIds = e.NeedIds;
        string docNumber = e.DocNumber;
        List<Need> needs = await LoadAsync(db, logger, needIds, ct);
        foreach (Guid missing in needIds.Except(needs.Select(n => n.Id)))
        {
            logger.LogWarning("NWF: need {NeedId} named by {DocNumber} was not found - skipped", missing, docNumber);
        }

        List<Need> changed = [];
        foreach (Need need in needs)
        {
            Result applied = e.Change(need);
            if (applied.IsFailure)
            {
                logger.LogInformation("NWF: need {Number} left as {Status} for {DocNumber} ({Code})", need.Number, need.Status, docNumber, applied.Error.Code);
                continue;
            }

            changed.Add(need);
        }

        if (e.AfterChange is not null && changed.Count > 0)
        {
            await e.AfterChange(changed);
        }

        await db.SaveChangesAsync(ct);
        foreach (Guid familyId in changed.Select(n => n.FamilyId).Distinct())
        {
            await FamilyTotalsService.RecomputeAsync(db, familyId, ct);
        }
    }
}

/// <summary>D12: the document was finished - each Draft need → «تم» (Completed), recording the document. A need already final
/// (a replay, or the Reversed event came first) is skipped.</summary>
internal sealed class NeedDocumentCompletedHandler(BeneficiariesDbContext db, ILogger<NeedDocumentCompletedHandler> logger)
    : IIntegrationEventHandler<NeedDocumentCompleted>
{
    public Task HandleAsync(NeedDocumentCompleted e, CancellationToken ct)
    {
        var document = new NeedDocumentLink(e.DocType, e.DocId, e.DocNumber);
        var change = new NeedEventChange(
            e.NeedIds, e.DocNumber, need => need.Complete(document, e.On), completed => CompleteSourceLinesAsync(completed, e.On, ct));
        return NeedEventBatch.ApplyAsync(db, logger, change, ct);
    }

    /// <summary>D28 «يكتمل عند اكتمال الاحتياج»: the source line of a need marked so is completed in the same transaction
    /// (the family key is held). A line already completed by hand, or deleted, is left as it is.</summary>
    private async Task CompleteSourceLinesAsync(IReadOnlyList<Need> completed, DateOnly on, CancellationToken ct)
    {
        Guid[] lineIds = [.. completed.Where(n => n.CompletesSourceExpense).Select(n => n.SourceExpenseLineId).OfType<Guid>()];
        if (lineIds.Length == 0)
        {
            return;
        }

        foreach (FamilyExpense line in await db.FamilyExpenses.Where(l => lineIds.Contains(l.Id)).ToListAsync(ct))
        {
            Result done = line.Complete(on);
            if (done.IsFailure)
            {
                logger.LogInformation("NWF: expense line {LineId} already completed ({Code})", line.Id, done.Error.Code);
            }
        }
    }
}

/// <summary>D11: the document was undone - each need it completed → «معكوس» (Reversed). A need still Draft (its Completed
/// event not handled yet) records the document and goes straight to Reversed (owner review of the N1 plan).</summary>
internal sealed class NeedDocumentReversedHandler(BeneficiariesDbContext db, ILogger<NeedDocumentReversedHandler> logger)
    : IIntegrationEventHandler<NeedDocumentReversed>
{
    public Task HandleAsync(NeedDocumentReversed e, CancellationToken ct)
    {
        var document = new NeedDocumentLink(e.DocType, e.DocId, e.DocNumber);
        string? reason = e.ReversalNumber is null ? e.Reason : $"{e.ReversalNumber}{(e.Reason is null ? "" : $" — {e.Reason}")}";
        var change = new NeedEventChange(e.NeedIds, e.DocNumber, need => need.Reverse(document, reason, e.On), null);
        return NeedEventBatch.ApplyAsync(db, logger, change, ct);
    }
}

/// <summary>The needs an event names, the document number (for the log lines), the change to each need, and an optional step
/// on the needs it changed (in the same transaction).</summary>
internal sealed record NeedEventChange(
    IReadOnlyList<Guid> NeedIds, string DocNumber, Func<Need, Result> Change, Func<IReadOnlyList<Need>, Task>? AfterChange);

/// <summary>NWF review fix 2: the one throw allowed in a need event handler. A need moved to another family between the unlocked
/// read and the family keys; the decorator rolls the delivery back with no inbox row and the outbox retries it (5 s, 10 s …),
/// and the next try reads the new family. A concurrency retry, never a business refusal: those log and skip.</summary>
internal sealed class NeedMovedRetryException(IReadOnlyList<Guid> needIds)
    : Exception($"NWF: need(s) {string.Join(", ", needIds)} moved to another family while loading; retried.")
{
    public IReadOnlyList<Guid> NeedIds { get; } = needIds;
}
