using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>ERD rule 15 (06 "Moves and merges"): on death or leaving, the person's Draft needs are cancelled («وفاة» / «ترك
/// الأسرة»); a final need stays as it is - it records what was done. The caller already holds the family key; the need keys
/// come after it.</summary>
internal static class NeedLifecycle
{
    public const string DeceasedReason = "وفاة";
    public const string LeftReason = "ترك الأسرة";

    public static async Task CancelDraftNeedsAsync(
        BeneficiariesDbContext db, Guid personId, BeneficiaryStatus status, DateOnly date, CancellationToken ct)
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

        // N2 seam (owner note on the N1 plan): from N2 a Draft need may have a Draft document waiting (D24). Cancelling it
        // here must then either unlink that document or refuse the status change with Need.HasLiveDocument - N2 decides
        // and adds the INeedUsageProbe check at this point. In N1 no module links a need yet.
        await AdvisoryLock.AcquireXactAsync(db, NeedLocks.Keys(ids), ct);
        string reason = status == BeneficiaryStatus.Deceased ? DeceasedReason : LeftReason;
        List<Need> needs = await db.Needs.Where(n => ids.Contains(n.Id) && n.Status == NeedStatus.Draft).ToListAsync(ct);
        foreach (Need need in needs)
        {
            need.Cancel(reason, date).ThrowIfFailed();
        }

        await db.SaveChangesAsync(ct);
    }
}
