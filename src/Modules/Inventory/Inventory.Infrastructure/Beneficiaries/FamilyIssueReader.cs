using Inventory.Contracts;
using Inventory.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>The same documents as <c>GET /api/inventory/families/{id}/issues</c>, named by their items.</summary>
internal sealed class FamilyIssueReader(InventoryDbContext db) : IFamilyIssueReader
{
#pragma warning disable AMS0002 // a family's history spans every warehouse that served it (AF-4); no quantity or value leaves.
    public async Task<IReadOnlyList<FamilyIssueRef>> GetAsync(IReadOnlyCollection<Guid> familyIds, CancellationToken ct = default)
    {
        Guid[] ids = [.. familyIds];
        var rows = await (
            from d in db.StockDocuments.AsNoTracking()
            join l in db.StockDocumentItems on d.Id equals l.DocumentId
            join i in db.Items on l.ItemId equals i.Id
            where d.IsActive && d.DocType == DocType.StockIssue && d.FamilyId != null && ids.Contains(d.FamilyId.Value) && d.Status != DocStatus.Draft
                && (d.IsReturn || d.IssueTo == IssueTo.Family)
                && l.NeedId == null
                && !db.StockDocumentItems.Any(s => s.Id == l.ReturnAgainstLineId && s.NeedId != null)
            select new
            {
                d.Id,
                d.Number,
                d.Status,
                d.PostingDate,
                d.IsReturn,
                WarehouseId = d.IsReturn ? d.TargetWarehouseId : d.SourceWarehouseId,
                d.ReturnAgainstId,
                d.ExternalRefType,
                d.ExternalRefId,
                l.LineNo,
                i.NameAr,
            }).ToListAsync(ct);
        Guid[] returned = [.. rows.Select(r => r.ReturnAgainstId).OfType<Guid>().Distinct()];
        var sources = returned.Length == 0 ? [] : await db.StockDocuments.AsNoTracking().Where(d => returned.Contains(d.Id))
            .Select(d => new { d.Id, d.ExternalRefType, d.ExternalRefId }).ToDictionaryAsync(d => d.Id, ct);
        return [.. rows.GroupBy(r => r.Id).Select(g =>
        {
            var d = g.First();
            var source = d.ReturnAgainstId is Guid against ? sources.GetValueOrDefault(against) : null;
            return new FamilyIssueRef(
                d.Id, d.Number, d.Status.ToString(), d.PostingDate, d.IsReturn, d.WarehouseId,
                [.. g.OrderBy(l => l.LineNo).Select(l => l.NameAr).Distinct()],
                source?.ExternalRefType ?? d.ExternalRefType, source?.ExternalRefId ?? d.ExternalRefId);
        })];
    }
#pragma warning restore AMS0002
}
