using Beneficiaries.Contracts;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

internal sealed class BeneficiaryDirectory(BeneficiariesDbContext db) : IBeneficiaryDirectory
{
    public async Task<IReadOnlyList<BeneficiaryRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await db.Beneficiaries.AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .Select(b => new BeneficiaryRef(b.Id, b.BeneficiaryNumber, b.FullNameAr, b.FullNameEn, b.CaseTypeId, b.IsActive))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> GetIdsByCaseTypeAsync(Guid caseTypeId, CancellationToken ct = default) =>
        await db.Beneficiaries.AsNoTracking()
            .Where(b => b.CaseTypeId == caseTypeId)
            .Select(b => b.Id)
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

        return await beneficiaries
            .OrderBy(b => b.FullNameAr).ThenBy(b => b.Id)
            .Take(take)
            .Select(b => new BeneficiaryRef(b.Id, b.BeneficiaryNumber, b.FullNameAr, b.FullNameEn, b.CaseTypeId, b.IsActive))
            .ToListAsync(ct);
    }
}
