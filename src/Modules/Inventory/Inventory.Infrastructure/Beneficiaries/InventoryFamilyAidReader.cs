using Beneficiaries.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Lending;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>The last stock issue submitted to each family, or the last lending handed over to it.</summary>
internal sealed class InventoryFamilyAidReader(InventoryDbContext db) : IFamilyAidReader
{
#pragma warning disable AMS0002 // the last aid date per family, org-wide by design: a date only, no document or warehouse leaves.
    public async Task<IReadOnlyDictionary<Guid, DateOnly>> LastAidAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. familyIds];
        var issues = db.StockDocuments
            .Where(d => d.FamilyId != null && ids.Contains(d.FamilyId.Value) && d.IsActive && d.DocType == DocType.StockIssue && !d.IsReturn
                && d.Status == DocStatus.Submitted)
            .Select(d => new { FamilyId = d.FamilyId!.Value, On = d.PostingDate });
        var lendings = db.Lendings
            .Where(l => ids.Contains(l.FamilyId) && l.Status != LendingStatus.Draft && l.Status != LendingStatus.Cancelled)
            .Select(l => new { l.FamilyId, On = l.LentOn });
        return await issues.Concat(lendings).GroupBy(x => x.FamilyId).Select(g => new { g.Key, On = g.Max(x => x.On) })
            .ToDictionaryAsync(x => x.Key, x => x.On, ct);
    }
#pragma warning restore AMS0002
}
