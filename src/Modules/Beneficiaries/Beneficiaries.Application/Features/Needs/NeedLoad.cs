using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>NWF: a need loaded for a write. Lock order (06): the family key (moves and merges take it) → the need key
/// (<see cref="NeedLocks.Key"/>, which Inventory and Finance take before they make a document from the need) → the tracked
/// read, so the instance is never stale. A sensitive need without Members.Health is 404, like a missing one.</summary>
internal static class NeedLoad
{
    public static async Task<Result<Need>> ForWriteAsync(BeneficiariesDbContext db, Guid needId, bool health, CancellationToken ct)
    {
        Guid? familyId = await db.Needs.Where(n => n.Id == needId).Select(n => (Guid?)n.FamilyId).FirstOrDefaultAsync(ct);
        if (familyId is null)
        {
            return CaseDataErrors.NeedNotFound;
        }

        // Two calls, not one: AcquireXactAsync sorts the keys it gets, and the family key must come first (a merge holds it
        // and then takes the need keys).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId.Value)], ct);
        await AdvisoryLock.AcquireXactAsync(db, [NeedLocks.Key(needId)], ct);
        Need? need = await db.Needs.FirstOrDefaultAsync(n => n.Id == needId, ct);
        if (need is not null && need.FamilyId != familyId)
        {
            // FC-FIX-1: moved by a merge between the unlocked read and the keys - the merge held both keys, so the new
            // family's key is free of it now; reread under it.
            await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(need.FamilyId)], ct);
            await db.Entry(need).ReloadAsync(ct);
        }

        return need is null || !health && await SensitiveNeeds.NeedIds(db).ContainsAsync(need.Id, ct)
            ? CaseDataErrors.NeedNotFound
            : need;
    }
}

/// <summary>NWF (D13/D24): what other modules' documents say about needs, as Arabic text for the errors - «مستند: ISS-…،
/// LND-…». Empty when nothing points at them. One batched call per probe.</summary>
internal static class NeedUsages
{
    public static async Task<(string All, string Drafts)> DescribeAsync(
        IEnumerable<INeedUsageProbe> probes, IReadOnlyCollection<Guid> needIds, CancellationToken ct)
    {
        List<string> all = [];
        List<string> drafts = [];
        foreach (INeedUsageProbe probe in probes)
        {
            foreach (NeedUsage usage in await probe.GetAsync(needIds, ct))
            {
                if (usage.Numbers.Count > 0)
                {
                    all.Add($"{usage.KindAr}: {string.Join("، ", usage.Numbers)}");
                }

                drafts.AddRange(usage.DraftNumbers);
            }
        }

        return (string.Join(" · ", all), string.Join("، ", drafts));
    }
}
