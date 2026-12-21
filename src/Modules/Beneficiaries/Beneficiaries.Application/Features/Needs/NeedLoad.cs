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
/// read, so the instance is never stale. A sensitive need without Members.Health is 404, like a missing one; a need moved to
/// another family before the family key was ours is 409 <c>Need.Moved</c> (no second family key: it would break the order).</summary>
internal static class NeedLoad
{
    public static async Task<Result<Need>> ForWriteAsync(BeneficiariesDbContext db, Guid needId, bool health, CancellationToken ct)
    {
        Guid? familyId = await FamilyOfAsync(db, needId, ct);
        if (familyId is null)
        {
            return CaseDataErrors.NeedNotFound;
        }

        // Two calls, not one: AcquireXactAsync sorts the keys it gets, and the family key must come first (a merge holds it
        // and then takes the need keys).
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(familyId.Value)], ct);
        Result recheck = await RecheckAsync(db, needId, familyId.Value, health, ct);
        if (recheck.IsFailure)
        {
            return recheck.Error;
        }

        await AdvisoryLock.AcquireXactAsync(db, [NeedLocks.Key(needId)], ct);
        Need? need = await db.Needs.FirstOrDefaultAsync(n => n.Id == needId, ct);
        return need is null ? CaseDataErrors.NeedNotFound : need;
    }

    private static Task<Guid?> FamilyOfAsync(BeneficiariesDbContext db, Guid needId, CancellationToken ct) =>
        db.Needs.AsNoTracking().Where(n => n.Id == needId).Select(n => (Guid?)n.FamilyId).FirstOrDefaultAsync(ct);

    /// <summary>Under the family key, untracked: gone or hidden → 404 first, so the 409 never tells a reader without
    /// Members.Health that a hidden need exists; moved by a merge or move before the key was ours → 409.</summary>
    private static async Task<Result> RecheckAsync(BeneficiariesDbContext db, Guid needId, Guid lockedFamilyId, bool health, CancellationToken ct)
    {
        Guid? now = await FamilyOfAsync(db, needId, ct);
        if (now is null || !health && await SensitiveNeeds.NeedIds(db).ContainsAsync(needId, ct))
        {
            return CaseDataErrors.NeedNotFound;
        }

        return now != lockedFamilyId ? NeedErrors.Moved : Result.Success();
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
