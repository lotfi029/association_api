using Beneficiaries.Contracts;
using Beneficiaries.Domain.Needs;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

/// <summary>LR (plan §7.1 fallback): <see cref="INeedLineDirectory"/> - the <c>SponsorshipNeedDirectory.CheckAsync</c> shape
/// without the sponsorable rule. A need's own <c>CategoryId</c> is its root (sensitive flag); the line's category names it.</summary>
internal sealed class NeedLineDirectory(BeneficiariesDbContext db) : INeedLineDirectory
{
    public async Task<NeedLineCheck> CheckAsync(Guid lineId, Guid familyId, bool includeSensitive, CancellationToken ct = default)
    {
        var row = await (
            from l in db.NeedLines.AsNoTracking()
            join n in db.Needs.AsNoTracking() on l.NeedId equals n.Id
            join r in db.NeedCategories.AsNoTracking() on n.CategoryId equals r.Id
            where l.Id == lineId
            select new { n.FamilyId, l.Status, r.IsSensitive }).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return NeedLineCheck.NotFound;
        }

        if (row.IsSensitive && !includeSensitive)
        {
            return NeedLineCheck.Forbidden;
        }

        if (row.FamilyId != familyId)
        {
            return NeedLineCheck.NotInFamily;
        }

        return NeedStatuses.IsOpen(row.Status) ? NeedLineCheck.Ok : NeedLineCheck.Closed;
    }

    public async Task<IReadOnlyList<NeedLineRef>> GetAsync(IReadOnlyCollection<Guid> lineIds, bool includeSensitive, CancellationToken ct = default)
    {
        if (lineIds.Count == 0)
        {
            return [];
        }

        var rows = await (
            from l in db.NeedLines.AsNoTracking()
            join n in db.Needs.AsNoTracking() on l.NeedId equals n.Id
            join r in db.NeedCategories.AsNoTracking() on n.CategoryId equals r.Id
            join c in db.NeedCategories.AsNoTracking() on l.CategoryId equals c.Id
            where lineIds.Contains(l.Id)
            select new { l.Id, l.NeedId, n.NeedNumber, n.FamilyId, n.BeneficiaryId, c.NameAr, l.Status, l.Frequency, r.IsSensitive, l.Priority }).ToListAsync(ct);
        return [.. rows.Select(r => new NeedLineRef(
            r.Id, r.NeedId, r.NeedNumber, r.FamilyId, r.BeneficiaryId, r.IsSensitive && !includeSensitive ? null : r.NameAr, r.Status.ToString(),
            r.Frequency == NeedFrequency.OneTime, r.IsSensitive, r.Priority == NeedPriority.Urgent))];
    }

    public async Task<IReadOnlyList<NeedLineRef>> GetOpenForFamilyAsync(Guid familyId, bool includeSensitive, CancellationToken ct = default)
    {
        var rows = await (
            from l in db.NeedLines.AsNoTracking()
            join n in db.Needs.AsNoTracking() on l.NeedId equals n.Id
            join r in db.NeedCategories.AsNoTracking() on n.CategoryId equals r.Id
            join c in db.NeedCategories.AsNoTracking() on l.CategoryId equals c.Id
            where n.FamilyId == familyId && NeedStatuses.Open.Contains(l.Status) && (includeSensitive || !r.IsSensitive)
            orderby n.NeedNumber descending, l.Id
            select new { l.Id, l.NeedId, n.NeedNumber, n.FamilyId, n.BeneficiaryId, c.NameAr, l.Status, l.Frequency, r.IsSensitive, l.Priority })
            .Take(200).ToListAsync(ct);
        return [.. rows.Select(r => new NeedLineRef(
            r.Id, r.NeedId, r.NeedNumber, r.FamilyId, r.BeneficiaryId, r.NameAr, r.Status.ToString(),
            r.Frequency == NeedFrequency.OneTime, r.IsSensitive, r.Priority == NeedPriority.Urgent))];
    }
}
