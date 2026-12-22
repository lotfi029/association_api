using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>ERD rule 15 (06 "Moves and merges"): on death or leaving, the person's Draft needs are cancelled («وفاة» / «ترك
/// الأسرة»); a final need stays as it is - it records what was done. The caller already holds the family key; the need keys
/// come after it. NWF N2 (D24): a Draft need with a Draft document waiting (an issue or lending made without the finishing
/// permission) is kept - what the family receives is locked on it (<c>Need.DocumentLocked</c>) and finishing it completes the need.</summary>
internal static class NeedLifecycle
{
    public const string DeceasedReason = "وفاة";
    public const string LeftReason = "ترك الأسرة";

    public static async Task CancelDraftNeedsAsync(
        BeneficiariesDbContext db, IEnumerable<INeedUsageProbe> probes, Guid personId, BeneficiaryStatus status, DateOnly date, CancellationToken ct)
    {
        if (status == BeneficiaryStatus.Active)
        {
            return;
        }

        Guid[] ids = await db.Needs.Where(n => n.BeneficiaryId == personId && n.Status == NeedStatus.Draft).Select(n => n.Id).ToArrayAsync(ct);
        if (ids.Length == 0)
        {
            return;
        }

        // N2 (the N1 seam): the need keys first, then the probes - a «تنفيذ» press for one of these needs holds the same key, so
        // its document is either already visible here or is made after this cancel (and then refused: the need is final).
        await AdvisoryLock.AcquireXactAsync(db, NeedLocks.Keys(ids), ct);
        HashSet<Guid> waiting = [];
        foreach (INeedUsageProbe probe in probes)
        {
            waiting.UnionWith((await probe.GetAsync(ids, ct)).Where(u => u.DraftNumbers.Count > 0).Select(u => u.NeedId));
        }

        string reason = status == BeneficiaryStatus.Deceased ? DeceasedReason : LeftReason;
        List<Need> needs = await db.Needs.Where(n => ids.Contains(n.Id) && n.Status == NeedStatus.Draft).ToListAsync(ct);
        foreach (Need need in needs.Where(n => !waiting.Contains(n.Id)))
        {
            need.Cancel(reason, date).ThrowIfFailed();
        }

        await db.SaveChangesAsync(ct);
    }
}
