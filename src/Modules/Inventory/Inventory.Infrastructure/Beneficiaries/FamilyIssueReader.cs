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
                SourceId = d.ReturnAgainstId ?? d.AmendedFromId,
                d.ExternalRefType,
                d.ExternalRefId,
                l.LineNo,
                i.NameAr,
            }).ToListAsync(ct);

        // The issue a return points to, and every document an amended one goes back to: one read per step of the longest chain.
        Dictionary<Guid, Source> sources = [];
        Guid[] next = [.. rows.Select(r => r.SourceId).OfType<Guid>().Distinct()];
        while (next.Length > 0)
        {
            List<Source> read = await db.StockDocuments.AsNoTracking().Where(d => next.Contains(d.Id))
                .Select(d => new Source(d.Id, d.AmendedFromId, d.ExternalRefType, d.ExternalRefId)).ToListAsync(ct);
            read.ForEach(s => sources.Add(s.Id, s));
            next = [.. read.Select(s => s.AmendedFromId).OfType<Guid>().Where(id => !sources.ContainsKey(id)).Distinct()];
        }

        Guid[] originals = [.. sources.Values.Where(s => s.AmendedFromId is null).Select(s => s.Id)];
        var made = originals.Length == 0 ? [] : await db.StockDocumentItems.AsNoTracking()
            .Where(l => originals.Contains(l.DocumentId) && l.NeedId != null)
            .Select(l => new { l.DocumentId, NeedId = l.NeedId!.Value }).Distinct().ToListAsync(ct);
        ILookup<Guid, Guid> needs = made.ToLookup(l => l.DocumentId, l => l.NeedId);

        return [.. rows.GroupBy(r => r.Id).Select(g =>
        {
            var d = g.First();
            Source? original = Original(sources, d.SourceId);
            return new FamilyIssueRef(
                d.Id, d.Number, d.Status.ToString(), d.PostingDate, d.IsReturn, d.WarehouseId,
                [.. g.OrderBy(l => l.LineNo).Select(l => l.NameAr).Distinct()],
                original?.ExternalRefType ?? d.ExternalRefType, original?.ExternalRefId ?? d.ExternalRefId,
                original is null ? [] : [.. needs[original.Id]]);
        })];
    }
#pragma warning restore AMS0002

    /// <summary>The first document of the chain: amending copies neither the need of a line nor the external reference.</summary>
    private static Source? Original(Dictionary<Guid, Source> sources, Guid? id)
    {
        Source? source = id is Guid first ? sources[first] : null;
        while (source?.AmendedFromId is Guid from)
        {
            source = sources[from];
        }

        return source;
    }

    private sealed record Source(Guid Id, Guid? AmendedFromId, string? ExternalRefType, Guid? ExternalRefId);
}
