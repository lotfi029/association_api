using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure.Sponsorships;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>RD2 (P4/S2): the active-sponsorship count per family for the families list - org-wide by design, counts only
/// (no amount, no number, no fund leaves Finance). SPM: the coverage of need lines and the families with a sponsorship
/// active in a month (org-wide; the Beneficiaries handler decides whether amounts are shown).</summary>
internal sealed class FinanceFamilySponsorshipReader(FinanceDbContext db, ISupplierDirectory suppliers) : IFamilySponsorshipReader
{
#pragma warning disable AMS0002 // RD2 (S2) + SPM (S8): org-wide family counts, need coverage and active families - no fund-scoped money list.
    public async Task<IReadOnlyDictionary<Guid, int>> CountActiveAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        if (familyIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        Guid[] ids = [.. familyIds];
        return await db.Sponsorships.AsNoTracking()
            .Where(s => s.Status == SponsorshipStatus.Active && ids.Contains(s.FamilyId))
            .GroupBy(s => s.FamilyId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
    }

    public async Task<IReadOnlyList<Guid>> ActiveFamilyIdsAsync(CancellationToken ct = default) =>
        await db.Sponsorships.AsNoTracking()
            .Where(s => s.Status == SponsorshipStatus.Active)
            .Select(s => s.FamilyId).Distinct().ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<LinkedSponsorship>>> CoverageAsync(
        IReadOnlyCollection<Guid> needLineIds, DateOnly month, CancellationToken ct = default)
    {
        if (needLineIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<LinkedSponsorship>>();
        }

        Guid[] ids = [.. needLineIds];
        List<MonthlyRow> rows = await MonthlyTermsLoader.LoadAsync(
            db, db.Sponsorships.Where(s => s.NeedLineId != null && ids.Contains(s.NeedLineId.Value)), ct);
        Dictionary<Guid, string> names = rows.Count == 0 ? [] : (await suppliers.GetAsync([.. rows.Select(r => r.SponsorSupplierId).Distinct()], ct))
            .ToDictionary(s => s.Id, s => s.NameAr);
        return rows.GroupBy(r => r.NeedLineId!.Value).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<LinkedSponsorship>)[.. g.OrderBy(r => r.Number).Select(r =>
            {
                decimal amount = SponsorMonthRules.AmountIn(r.Terms, month);
                return new LinkedSponsorship(r.Id, r.Number, r.SponsorSupplierId, names.GetValueOrDefault(r.SponsorSupplierId, ""),
                    amount > 0 ? amount : r.MonthlyAmount, amount > 0, r.Status.ToString());
            })]);
    }

    public async Task<IReadOnlyList<Guid>> ActiveForFamiliesAsync(IReadOnlyCollection<Guid>? familyIds, DateOnly month, CancellationToken ct = default)
    {
        Guid[]? ids = familyIds is null ? null : [.. familyIds];
        IQueryable<Sponsorship> q = db.Sponsorships;
        if (ids is not null)
        {
            q = q.Where(s => ids.Contains(s.FamilyId));
        }

        List<MonthlyRow> monthly = await MonthlyTermsLoader.LoadAsync(db, q, ct);
        HashSet<Guid> active = [.. monthly.Where(r => SponsorMonthRules.AmountIn(r.Terms, month) > 0).Select(r => r.FamilyId)];
        active.UnionWith(await q.AsNoTracking().Where(s => s.Model == SponsorshipModel.Legacy && s.Status == SponsorshipStatus.Active)
            .Select(s => s.FamilyId).Distinct().ToListAsync(ct));
        return [.. active];
    }
#pragma warning restore AMS0002
}
