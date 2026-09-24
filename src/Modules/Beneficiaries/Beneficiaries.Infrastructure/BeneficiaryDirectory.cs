using Beneficiaries.Contracts;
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
}
