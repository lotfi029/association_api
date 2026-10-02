using Beneficiaries.Contracts;
using Beneficiaries.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Infrastructure;

internal sealed class BeneficiaryNeedReader(BeneficiariesDbContext db) : IBeneficiaryNeedReader
{
    public async Task<IReadOnlyList<NeedSnapshot>> GetAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default) =>
        await db.BeneficiaryNeeds.AsNoTracking()
            .Where(n => needIds.Contains(n.Id))
            .Select(n => new NeedSnapshot(
                n.Id, n.BeneficiaryId, n.ProductId, n.RequiredQuantity, n.Frequency.ToString(), n.StartDate, n.EndDate, n.Status.ToString()))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<NeedSnapshot>> GetActiveAllAsync(CancellationToken ct = default) =>
        await db.BeneficiaryNeeds.AsNoTracking()
            .Where(n => n.Status == NeedStatus.Active)
            .Select(n => new NeedSnapshot(
                n.Id, n.BeneficiaryId, n.ProductId, n.RequiredQuantity, n.Frequency.ToString(), n.StartDate, n.EndDate, n.Status.ToString()))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<NeedSnapshot>> GetActiveForBeneficiaryAsync(
        Guid beneficiaryId, IReadOnlyCollection<Guid> productIds, CancellationToken ct = default) =>
        await db.BeneficiaryNeeds.AsNoTracking()
            .Where(n => n.BeneficiaryId == beneficiaryId && n.Status == NeedStatus.Active && productIds.Contains(n.ProductId))
            .Select(n => new NeedSnapshot(
                n.Id, n.BeneficiaryId, n.ProductId, n.RequiredQuantity, n.Frequency.ToString(), n.StartDate, n.EndDate, n.Status.ToString()))
            .ToListAsync(ct);
}
