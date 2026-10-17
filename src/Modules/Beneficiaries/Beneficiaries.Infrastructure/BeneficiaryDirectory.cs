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

        string? pattern = LikePattern.Contains(search);
        if (pattern is not null)
        {
            beneficiaries = beneficiaries.Where(b =>
                EF.Functions.ILike(b.BeneficiaryNumber, pattern, LikePattern.EscapeChar)
                || EF.Functions.ILike(b.FullNameAr, pattern, LikePattern.EscapeChar));
        }

        return await WithCaseTypesAsync(await beneficiaries
            .OrderBy(b => b.FullNameAr).ThenBy(b => b.Id)
            .Take(take)
            .Select(b => new Row(b.Id, b.BeneficiaryNumber, b.FullNameAr, b.IsActive))
            .ToListAsync(ct), ct);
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
