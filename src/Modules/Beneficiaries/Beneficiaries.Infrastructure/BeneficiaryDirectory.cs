using Beneficiaries.Contracts;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

internal sealed class BeneficiaryDirectory(BeneficiariesDbContext db) : IBeneficiaryDirectory
{
    public async Task<IReadOnlyList<BeneficiaryRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await WithCaseTypesAsync(await db.Beneficiaries.AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .Select(b => new Row(b.Id, b.BeneficiaryNumber, b.FullNameAr, b.IsActive))
            .ToListAsync(ct), ct);

    /// <summary>BS-A2: any match among the beneficiary's case types.</summary>
    public async Task<IReadOnlyList<Guid>> GetIdsByCaseTypeAsync(Guid caseTypeId, CancellationToken ct = default) =>
        await db.BeneficiaryCaseTypes.AsNoTracking()
            .Where(l => l.CaseTypeId == caseTypeId)
            .Select(l => l.BeneficiaryId)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<BeneficiaryRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default)
    {
        IQueryable<Domain.Beneficiary> beneficiaries = db.Beneficiaries.AsNoTracking();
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
            .OrderBy(b => b.FullNameAr).ThenBy(b => b.Id)
            .Take(take)
            .Select(b => new Row(b.Id, b.BeneficiaryNumber, b.FullNameAr, b.IsActive))
            .ToListAsync(ct), ct);
    }

    /// <summary>FAM-A2: any status, never filtered; no health data leaves.</summary>
    public Task<IReadOnlyList<FamilyMemberRef>> GetMembersAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        ToMemberRefsAsync(db.FamilyMembers.AsNoTracking().Where(m => ids.Contains(m.Id)), ct);

    /// <summary>FAM-A6: the members of one family (only <c>Status == Active</c> when <paramref name="activeOnly"/>); the same
    /// projection as <see cref="GetMembersAsync"/> - no health data leaves.</summary>
    public Task<IReadOnlyList<FamilyMemberRef>> GetFamilyMembersAsync(Guid familyId, bool activeOnly, CancellationToken ct = default) =>
        ToMemberRefsAsync(
            db.FamilyMembers.AsNoTracking().Where(m => m.FamilyId == familyId && (!activeOnly || m.Status == Domain.MemberStatus.Active)), ct);

    /// <summary>The one member projection both member reads share: only the <see cref="FamilyMemberRef"/> columns.</summary>
    private static async Task<IReadOnlyList<FamilyMemberRef>> ToMemberRefsAsync(IQueryable<Domain.FamilyMember> members, CancellationToken ct) =>
        [.. (await members
                .Select(m => new { m.Id, m.MemberNumber, m.FullNameAr, m.FamilyId, m.Relation, m.RelationOther, m.Status, m.IsOrphan })
                .ToListAsync(ct))
            .Select(m => new FamilyMemberRef(
                m.Id, m.MemberNumber, m.FullNameAr, m.FamilyId, Domain.FamilyLabels.RelationAr(m.Relation, m.RelationOther),
                m.Status == Domain.MemberStatus.Active, m.IsOrphan))];

    /// <summary>FAM-A4: follows <c>MergedIntoId</c> (a merge never targets a merged family, so a chain is short; the cap is a
    /// guard against a corrupted cycle, never a real case).</summary>
    public async Task<Guid> ResolveSurvivingFamilyAsync(Guid familyId, CancellationToken ct = default)
    {
        Guid current = familyId;
        for (int hop = 0; hop < 16; hop++)
        {
            Guid? next = await db.Beneficiaries.AsNoTracking().Where(b => b.Id == current).Select(b => b.MergedIntoId).FirstOrDefaultAsync(ct);
            if (next is not Guid into)
            {
                return current;
            }

            current = into;
        }

        return current;
    }

    private sealed record Row(Guid Id, string Number, string FullNameAr, bool IsActive);

    /// <summary>One query for the rows' case-type ids (BS-A2), whatever the row count.</summary>
    private async Task<IReadOnlyList<BeneficiaryRef>> WithCaseTypesAsync(List<Row> rows, CancellationToken ct)
    {
        Guid[] ids = [.. rows.Select(r => r.Id)];
        ILookup<Guid, Guid> links = (await db.BeneficiaryCaseTypes.AsNoTracking()
                .Where(l => ids.Contains(l.BeneficiaryId))
                .Select(l => new { l.BeneficiaryId, l.CaseTypeId })
                .ToListAsync(ct))
            .ToLookup(l => l.BeneficiaryId, l => l.CaseTypeId);
        return [.. rows.Select(r => new BeneficiaryRef(r.Id, r.Number, r.FullNameAr, r.IsActive, [.. links[r.Id].Order()]))];
    }
}
