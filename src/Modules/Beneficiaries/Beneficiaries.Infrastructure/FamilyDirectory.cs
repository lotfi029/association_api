using Beneficiaries.Contracts;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

internal sealed class FamilyDirectory(BeneficiariesDbContext db) : IFamilyDirectory
{
    public async Task<IReadOnlyList<FamilyRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await WithCaseTypesAsync(await db.Families.AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .Select(b => new Row(b.Id, b.FamilyNumber, b.NameAr, b.IsActive, b.Status == Domain.FamilyStatus.Suspended, b.Phone, b.PriorityId, b.NetIncome))
            .ToListAsync(ct), ct);

    /// <summary>BS-A2: any match among the beneficiary's case types.</summary>
    public async Task<IReadOnlyList<Guid>> GetIdsByCaseTypeAsync(Guid caseTypeId, CancellationToken ct = default) =>
        await db.FamilyCaseTypes.AsNoTracking()
            .Where(l => l.CaseTypeId == caseTypeId)
            .Select(l => l.FamilyId)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FamilyRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default)
    {
        IQueryable<Domain.Family> beneficiaries = db.Families.AsNoTracking();
        if (activeOnly)
        {
            beneficiaries = beneficiaries.Where(b => b.IsActive);
        }

        // FAM-A2: the family search (its own name/number, or any member's name, number or national id).
        if (FamilySearch.For(search) is FamilySearch.Pattern pattern)
        {
            beneficiaries = FamilySearch.Apply(db, beneficiaries, pattern);
        }

        return await WithCaseTypesAsync(await beneficiaries
            .OrderBy(b => b.NameAr).ThenBy(b => b.Id)
            .Take(take)
            .Select(b => new Row(b.Id, b.FamilyNumber, b.NameAr, b.IsActive, b.Status == Domain.FamilyStatus.Suspended, b.Phone, b.PriorityId, b.NetIncome))
            .ToListAsync(ct), ct);
    }

    public async Task<IReadOnlyList<FamilyListRef>> ListAllAsync(CancellationToken ct = default) =>
        await db.Families.AsNoTracking()
            .OrderBy(b => b.Id)
            .Select(b => new FamilyListRef(b.Id, b.FamilyNumber, b.NameAr, b.IsActive))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> SearchIdsByNameAsync(string? search, int take, CancellationToken ct = default) =>
        LikePattern.Contains(search) is not string pattern
            ? []
            : await db.Families.AsNoTracking()
                .Where(b => EF.Functions.ILike(b.NameAr, pattern, LikePattern.EscapeChar))
                .OrderBy(b => b.Id)
                .Take(take)
                .Select(b => b.Id)
                .ToListAsync(ct);

    /// <summary>FAM-A2: any status, never filtered; no health data leaves.</summary>
    public Task<IReadOnlyList<BeneficiaryRef>> GetBeneficiariesByIdAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        ToMemberRefsAsync(db.Beneficiaries.AsNoTracking().Where(m => ids.Contains(m.Id)), ct);

    /// <summary>FAM-A6: the members of one family (only <c>Status == Active</c> when <paramref name="activeOnly"/>); the same
    /// projection as <see cref="GetBeneficiariesByIdAsync"/> - no health data leaves.</summary>
    public Task<IReadOnlyList<BeneficiaryRef>> GetBeneficiariesAsync(Guid familyId, bool activeOnly, CancellationToken ct = default) =>
        ToMemberRefsAsync(
            db.Beneficiaries.AsNoTracking().Where(m => m.FamilyId == familyId && (!activeOnly || m.Status == Domain.BeneficiaryStatus.Active)), ct);

    /// <summary>The one member projection both member reads share: only the <see cref="BeneficiaryRef"/> columns.</summary>
    private static async Task<IReadOnlyList<BeneficiaryRef>> ToMemberRefsAsync(IQueryable<Domain.Beneficiary> members, CancellationToken ct) =>
        [.. (await members
                .Select(m => new { m.Id, m.BeneficiaryNumber, m.FullNameAr, m.FamilyId, m.Relation, m.RelationOther, m.Status, m.IsOrphan })
                .ToListAsync(ct))
            .Select(m => new BeneficiaryRef(
                m.Id, m.BeneficiaryNumber, m.FullNameAr, m.FamilyId, Domain.FamilyLabels.RelationAr(m.Relation, m.RelationOther),
                m.Status == Domain.BeneficiaryStatus.Active, m.IsOrphan))];

    /// <summary>FAM-A4: follows <c>MergedIntoId</c> (a merge never targets a merged family, so a chain is short; the cap is a
    /// guard against a corrupted cycle, never a real case).</summary>
    public async Task<Guid> ResolveSurvivingFamilyAsync(Guid familyId, CancellationToken ct = default)
    {
        Guid current = familyId;
        for (int hop = 0; hop < 16; hop++)
        {
            Guid? next = await db.Families.AsNoTracking().Where(b => b.Id == current).Select(b => b.MergedIntoId).FirstOrDefaultAsync(ct);
            if (next is not Guid into)
            {
                return current;
            }

            current = into;
        }

        return current;
    }

    public async Task<IReadOnlyDictionary<Guid, Guid>> ResolveSurvivingFamiliesAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        if (familyIds.Count == 0)
        {
            return new Dictionary<Guid, Guid>();
        }

        Dictionary<Guid, Guid> merged = await db.Families.AsNoTracking().Where(b => b.MergedIntoId != null)
            .Select(b => new { b.Id, Into = b.MergedIntoId!.Value })
            .ToDictionaryAsync(b => b.Id, b => b.Into, ct);
        Dictionary<Guid, Guid> survivors = [];
        foreach (Guid id in familyIds)
        {
            Guid current = id;
            for (int hop = 0; hop < 16 && merged.TryGetValue(current, out Guid into); hop++)
            {
                current = into;
            }

            survivors[id] = current;
        }

        return survivors;
    }

    public async Task<IReadOnlyList<Guid>> GetHouseholdIdsAsync(Guid familyId, CancellationToken ct = default) =>
        await FamilyHousehold.IdsAsync(db, await ResolveSurvivingFamilyAsync(familyId, ct), ct) ?? [];

    public async Task<IReadOnlyDictionary<Guid, PriorityRef>> GetPrioritiesAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        if (familyIds.Count == 0)
        {
            return new Dictionary<Guid, PriorityRef>();
        }

        var rows = await (
            from f in db.Families.AsNoTracking()
            join p in db.BeneficiaryPriorities.AsNoTracking() on f.PriorityId equals p.Id
            where familyIds.Contains(f.Id)
            select new { f.Id, PriorityId = p.Id, p.NameAr, p.Rank, p.ColorToken }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => new PriorityRef(r.PriorityId, r.NameAr, r.Rank, r.ColorToken));
    }

    private sealed record Row(Guid Id, string Number, string FullNameAr, bool IsActive, bool IsSuspended, string? Phone, Guid? PriorityId, decimal NetIncome);

    /// <summary>One query for the rows' case-type ids (BS-A2), whatever the row count.</summary>
    private async Task<IReadOnlyList<FamilyRef>> WithCaseTypesAsync(List<Row> rows, CancellationToken ct)
    {
        Guid[] ids = [.. rows.Select(r => r.Id)];
        ILookup<Guid, Guid> links = (await db.FamilyCaseTypes.AsNoTracking()
                .Where(l => ids.Contains(l.FamilyId))
                .Select(l => new { l.FamilyId, l.CaseTypeId })
                .ToListAsync(ct))
            .ToLookup(l => l.FamilyId, l => l.CaseTypeId);
        return [.. rows.Select(r => new FamilyRef(r.Id, r.Number, r.FullNameAr, r.IsActive, [.. links[r.Id].Order()], r.IsSuspended, r.Phone, r.PriorityId, r.NetIncome))];
    }
}
