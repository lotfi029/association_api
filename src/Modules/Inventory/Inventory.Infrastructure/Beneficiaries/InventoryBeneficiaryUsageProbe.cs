using Beneficiaries.Contracts;
using Inventory.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>BS-A4: Inventory's rows pointing at a beneficiary - distributions and returns, every status (a cancelled
/// or draft document still names the beneficiary). Org-wide by design: a delete must see every warehouse.</summary>
internal sealed class InventoryFamilyUsageProbe(InventoryDbContext db) : IFamilyUsageProbe
{
#pragma warning disable AMS0002 // BS-A4: a beneficiary delete's usage count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<FamilyUsage>> CountAsync(Guid beneficiaryId, CancellationToken ct = default) =>
    [
        // INV3: a distribution is a stock issue to the family, a return its SI return (a deleted draft is gone).
        new("المخزون", "توزيعات", await db.StockDocuments.CountAsync(e => e.FamilyId == beneficiaryId && e.IsActive && e.DocType == DocType.StockIssue && !e.IsReturn, ct),
            await db.StockDocuments.CountAsync(e => e.FamilyId == beneficiaryId && e.IsActive && e.DocType == DocType.StockIssue && !e.IsReturn && e.Status == DocStatus.Cancelled, ct)),
        new("المخزون", "مرتجعات", await db.StockDocuments.CountAsync(e => e.FamilyId == beneficiaryId && e.IsActive && e.DocType == DocType.StockIssue && e.IsReturn, ct),
            await db.StockDocuments.CountAsync(e => e.FamilyId == beneficiaryId && e.IsActive && e.DocType == DocType.StockIssue && e.IsReturn && e.Status == DocStatus.Cancelled, ct)),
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
        // INV2 review S4 K-3: a stock entry may name the person it was for.
        // RVF: every entry naming the person, a discarded (inactive) draft included - it still holds the id (the probe rule:
        // count every status); discarded drafts are reported with the cancelled share.
        new("المخزون", "حركات مخزون", await db.StockDocuments.CountAsync(e => e.BeneficiaryId == memberId, ct),
            await db.StockDocuments.CountAsync(e => e.BeneficiaryId == memberId && (!e.IsActive || e.Status == DocStatus.Cancelled), ct)),
    ];
#pragma warning restore AMS0002

    public Task<IReadOnlyList<LiveBeneficiaryUsage>> LiveAsync(Guid memberId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<LiveBeneficiaryUsage>>([]);
}
