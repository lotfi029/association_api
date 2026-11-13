using Beneficiaries.Contracts;
using Inventory.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>FAM-A4 (FAM-A0 R4/§6): draft distributions and returns on a family a merge would make inactive - they could
/// never be confirmed afterwards. Org-wide by design: a merge must see every warehouse.</summary>
internal sealed class InventoryFamilyRestructureBlockerProbe(InventoryDbContext db) : IFamilyRestructureBlockerProbe
{
#pragma warning disable AMS0002 // FAM-A4: a family merge's blocker count - org-wide by design, counts only (no row leaves).
    public async Task<IReadOnlyList<FamilyRestructureBlocker>> CountAsync(Guid familyId, CancellationToken ct = default) =>
    [
        new("draftDistribution", "المخزون", "توزيعات مسودة",
            await db.StockDocuments.CountAsync(e => e.FamilyId == familyId && e.IsActive && e.DocType == DocType.StockIssue && !e.IsReturn && e.Status == DocStatus.Draft, ct)),
        new("draftReturn", "المخزون", "مرتجعات مسودة",
            await db.StockDocuments.CountAsync(e => e.FamilyId == familyId && e.IsActive && e.DocType == DocType.StockIssue && e.IsReturn && e.Status == DocStatus.Draft, ct)),

        // LR (owner review R6): a Draft lending would be stranded on the merged family; open ones follow the survivor.
        new(FamilyRestructureBlockerCodes.DraftLending, "المخزون", "إعارات مسودة",
            await db.Lendings.CountAsync(l => l.FamilyId == familyId && l.Status == Domain.Lending.LendingStatus.Draft, ct)),
    ];

    /// <summary>LR (owner review R1): the lent units these people still hold (open lines on lendings naming them) - a move is
    /// refused while any; a death only warns.</summary>
    public async Task<IReadOnlyList<FamilyRestructureBlocker>> CountForMembersAsync(
        Guid familyId, IReadOnlyCollection<Guid> memberIds, CancellationToken ct = default) =>
    [
        new(FamilyRestructureBlockerCodes.OpenLending, "المخزون", "عهد معارة",
            await db.LendingItems.CountAsync(i => i.HandedOverAtUtc != null && i.ClosedAtUtc == null
                && db.Lendings.Any(l => l.Id == i.LendingId && l.FamilyId == familyId && l.BeneficiaryId != null && memberIds.Contains(l.BeneficiaryId.Value)), ct)),
    ];
#pragma warning restore AMS0002
}
