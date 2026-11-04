using Beneficiaries.Contracts;
using Beneficiaries.Domain.Needs;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

/// <summary>SPM (plan §5): the «بنود كفالة» read for Finance - set-based, AsNoTracking, org-wide. A line is a sponsorship
/// line when its need's ROOT (a need's own CategoryId) is flagged <c>IsSponsorable</c>; without Health (M6/S8) a line under
/// a sensitive root is left out of every list and count.</summary>
internal sealed class SponsorshipNeedDirectory(BeneficiariesDbContext db) : ISponsorshipNeedDirectory
{
    private sealed class Raw
    {
        public Guid Id { get; init; }
        public Guid NeedId { get; init; }
        public Guid FamilyId { get; init; }
        public string FamilyNumber { get; init; } = "";
        public string FamilyNameAr { get; init; } = "";
        public Guid? VillageId { get; init; }
        public Guid? BeneficiaryId { get; init; }
        public Guid CategoryId { get; init; }
        public Guid RootId { get; init; }
        public string RootNameAr { get; init; } = "";
        public decimal TotalCost { get; init; }
        public NeedFrequency Frequency { get; init; }
        public NeedLineStatus Status { get; init; }
        public NeedPriority Priority { get; init; }
        public DateOnly StatusDate { get; init; }
        public DateOnly RequestedOn { get; init; }
        public bool IsSensitive { get; init; }
    }

    private IQueryable<Raw> Lines(bool includeSensitive) =>
        from l in db.NeedLines.AsNoTracking()
        join n in db.Needs.AsNoTracking() on l.NeedId equals n.Id
        join r in db.NeedCategories.AsNoTracking() on n.CategoryId equals r.Id
        join f in db.Families.AsNoTracking() on n.FamilyId equals f.Id
        where r.IsSponsorable && (includeSensitive || !r.IsSensitive)
        select new Raw
        {
            Id = l.Id,
            NeedId = n.Id,
            FamilyId = f.Id,
            FamilyNumber = f.FamilyNumber,
            FamilyNameAr = f.NameAr,
            VillageId = f.VillageId,
            BeneficiaryId = n.BeneficiaryId,
            CategoryId = l.CategoryId,
            RootId = r.Id,
            RootNameAr = r.NameAr,
            TotalCost = l.TotalCost,
            Frequency = l.Frequency,
            Status = l.Status,
            Priority = l.Priority,
            StatusDate = l.StatusDate,
            RequestedOn = n.RequestedOn,
            IsSensitive = r.IsSensitive,
        };

    public async Task<IReadOnlyList<SponsorshipNeedLine>> GetForFamilyAsync(Guid familyId, bool includeSensitive, CancellationToken ct = default) =>
        await MapAsync(await Lines(includeSensitive).Where(x => x.FamilyId == familyId)
            .OrderBy(x => x.Status == NeedLineStatus.Cancelled).ThenBy(x => x.Priority).ThenBy(x => x.StatusDate).ThenBy(x => x.Id)
            .ToListAsync(ct), ct);

    public async Task<IReadOnlyList<SponsorshipNeedLine>> GetAsync(IReadOnlyCollection<Guid> lineIds, bool includeSensitive, CancellationToken ct = default)
    {
        // S7: queried even for no id, so a list's command count never depends on its rows.
        Guid[] ids = [.. lineIds];
        return await MapAsync(await Lines(includeSensitive).Where(x => ids.Contains(x.Id)).ToListAsync(ct), ct);
    }

    public async Task<(IReadOnlyList<SponsorshipNeedLine> Items, int Total)> GetWaitingAsync(
        int page, int pageSize, bool includeSensitive, CancellationToken ct = default)
    {
        IQueryable<Raw> q = Lines(includeSensitive).Where(x => x.Status == NeedLineStatus.Waiting);
        int total = await q.CountAsync(ct);
        List<Raw> rows = await q.OrderBy(x => x.Priority).ThenBy(x => x.StatusDate).ThenBy(x => x.Id)
            .Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (await MapAsync(rows, ct), total);
    }

    public async Task<IReadOnlyList<Guid>> GetHouseholdsWithNeedsAsync(bool includeSensitive, CancellationToken ct = default) =>
        await Lines(includeSensitive).Where(x => x.Status != NeedLineStatus.Cancelled).Select(x => x.FamilyId).Distinct().ToListAsync(ct);

    public Task<int> CountWaitingAsync(bool includeSensitive, CancellationToken ct = default) =>
        Lines(includeSensitive).CountAsync(x => x.Status == NeedLineStatus.Waiting, ct);

    public async Task<IReadOnlyDictionary<Guid, int>> WaitingCountsAsync(
        IReadOnlyCollection<Guid> familyIds, bool includeSensitive, CancellationToken ct = default)
    {
        if (familyIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        Guid[] ids = [.. familyIds];
        return await Lines(includeSensitive).Where(x => x.Status == NeedLineStatus.Waiting && ids.Contains(x.FamilyId))
            .GroupBy(x => x.FamilyId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
    }

    public async Task<SponsorshipNeedCheck> CheckAsync(Guid lineId, Guid familyId, bool includeSensitive, CancellationToken ct = default)
    {
        var row = await (
            from l in db.NeedLines.AsNoTracking()
            join n in db.Needs.AsNoTracking() on l.NeedId equals n.Id
            join r in db.NeedCategories.AsNoTracking() on n.CategoryId equals r.Id
            where l.Id == lineId
            select new { n.FamilyId, l.Status, r.IsSponsorable, r.IsSensitive }).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return SponsorshipNeedCheck.NotFound;
        }

        if (row.IsSensitive && !includeSensitive)
        {
            return SponsorshipNeedCheck.Forbidden;
        }

        if (row.FamilyId != familyId)
        {
            return SponsorshipNeedCheck.NotInFamily;
        }

        if (!row.IsSponsorable)
        {
            return SponsorshipNeedCheck.NotSponsorable;
        }

        return NeedStatuses.IsOpen(row.Status) ? SponsorshipNeedCheck.Ok : SponsorshipNeedCheck.Closed;
    }

    public async Task<bool> IsSponsorableCategoryAsync(Guid categoryId, CancellationToken ct = default)
    {
        List<NeedCategory> all = await db.NeedCategories.AsNoTracking().ToListAsync(ct);
        var byId = all.ToDictionary(c => c.Id);
        if (!byId.TryGetValue(categoryId, out NeedCategory? c) || !c.IsSelectable || !c.IsActive)
        {
            return false;
        }

        NeedCategory root = c;
        while (root.ParentId is Guid p && byId.TryGetValue(p, out NeedCategory? parent))
        {
            root = parent;
        }

        return root.IsSponsorable && root.IsActive;
    }

    /// <summary>S7: always three name reads (people, categories, villages), whatever the rows - a fixed command count.</summary>
    private async Task<IReadOnlyList<SponsorshipNeedLine>> MapAsync(List<Raw> rows, CancellationToken ct)
    {
        Guid[] personIds = [.. rows.Where(r => r.BeneficiaryId is not null).Select(r => r.BeneficiaryId!.Value).Distinct()];
        Guid[] categoryIds = [.. rows.Select(r => r.CategoryId).Distinct()];
        Guid[] villageIds = [.. rows.Where(r => r.VillageId is not null).Select(r => r.VillageId!.Value).Distinct()];
        Dictionary<Guid, string> people = await db.Beneficiaries.AsNoTracking()
            .Where(b => personIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.FullNameAr, ct);
        Dictionary<Guid, string> categories = await db.NeedCategories.AsNoTracking()
            .Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
        Dictionary<Guid, string> villages = await db.Villages.AsNoTracking()
            .Where(v => villageIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.NameAr, ct);
        return [.. rows.Select(r => new SponsorshipNeedLine(
            r.Id, r.NeedId, r.FamilyId, r.FamilyNumber, r.FamilyNameAr, r.VillageId is Guid v ? villages.GetValueOrDefault(v) : null,
            r.BeneficiaryId, r.BeneficiaryId is Guid b ? people.GetValueOrDefault(b) : null,
            r.CategoryId, categories.GetValueOrDefault(r.CategoryId, r.RootNameAr), r.RootId, r.RootNameAr,
            MonthlyOf(r.TotalCost, r.Frequency), r.Status.ToString(), r.Priority.ToString(), r.StatusDate, r.RequestedOn, r.IsSensitive))];
    }

    /// <summary>A line's monthly amount: Monthly = its total; Yearly = total ÷ 12; one-time = its total.</summary>
    public static decimal MonthlyOf(decimal total, NeedFrequency frequency) =>
        frequency == NeedFrequency.Yearly ? Math.Round(total / 12m, 2) : total;
}
