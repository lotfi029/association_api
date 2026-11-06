using Beneficiaries.Contracts;
using Inventory.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Inventory's rows pointing at a beneficiary - distributions and returns, every status (a cancelled
/// or draft document still names the beneficiary). Org-wide by design: a delete must see every warehouse.</summary>
internal sealed class InventoryFamilyUsageProbe(InventoryDbContext db) : IFamilyUsageProbe
{
#pragma warning disable AMS0002 // BS-A4: a beneficiary delete's usage count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default) =>
    [
        new("المخزون", "توزيعات", await db.Distributions.CountAsync(d => d.FamilyId == beneficiaryId, ct),
            await db.Distributions.CountAsync(d => d.FamilyId == beneficiaryId && d.Status == DistributionStatus.Cancelled, ct)),
        new("المخزون", "مرتجعات", await db.StockReturns.CountAsync(r => r.FamilyId == beneficiaryId, ct),
            await db.StockReturns.CountAsync(r => r.FamilyId == beneficiaryId && r.Status == ReturnStatus.Cancelled, ct)),
        new("المخزون", "إعارات", await db.Lendings.CountAsync(l => l.FamilyId == beneficiaryId || l.MergedFromFamilyId == beneficiaryId, ct),
            await db.Lendings.CountAsync(l => (l.FamilyId == beneficiaryId || l.MergedFromFamilyId == beneficiaryId) && l.Status == Domain.Lending.LendingStatus.Cancelled, ct)),
    ];
#pragma warning restore AMS0002
}

/// <summary>LR: lendings naming a person (any status) - a person delete must see them. <b>Owner review R1:</b>
/// <see cref="LiveAsync"/> returns nothing - an open lending never blocks a death or a departure (the status response warns
/// instead, and the move is refused through <c>IFamilyRestructureBlockerProbe.CountForMembersAsync</c>).</summary>
internal sealed class InventoryPersonUsageProbe(InventoryDbContext db) : IBeneficiaryUsageProbe
{
#pragma warning disable AMS0002 // LR: a person delete's usage count - org-wide by design, counts only (the BS-A4 shape).
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid memberId, CancellationToken ct = default) =>
    [
        new("المخزون", "إعارات", await db.Lendings.CountAsync(l => l.BeneficiaryId == memberId, ct),
            await db.Lendings.CountAsync(l => l.BeneficiaryId == memberId && l.Status == Domain.Lending.LendingStatus.Cancelled, ct)),
    ];
#pragma warning restore AMS0002

    public Task<IReadOnlyList<LiveBeneficiaryUsage>> LiveAsync(Guid memberId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LiveBeneficiaryUsage>>([]);
}
