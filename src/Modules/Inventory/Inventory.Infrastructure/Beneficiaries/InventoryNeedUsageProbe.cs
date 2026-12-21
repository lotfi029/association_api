using Beneficiaries.Contracts.Needs;
using Inventory.Domain.Documents;
using Inventory.Domain.Lending;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>NWF N2 (04 "Contracts", D13/D24): Inventory's documents that point at needs - stock issue lines (any status of a
/// document that was not deleted as a Draft), lendings (any status) and purchase-order need rows (history: a number, never a
/// Draft that waits). <c>DraftNumbers</c> = the Draft issues and lendings waiting to be finished. Batched, three queries.</summary>
internal sealed class InventoryNeedUsageProbe(InventoryDbContext db) : INeedUsageProbe
{
#pragma warning disable AMS0002 // NWF (D13/D24): which documents point at these needs - org-wide by design (a delete or edit must see every warehouse); numbers only.
    public async Task<IReadOnlyList<NeedUsage>> GetAsync(IReadOnlyCollection<Guid> needIds, CancellationToken ct = default)
    {
        if (needIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. needIds.Distinct()];
        var issues = await db.StockDocumentItems.AsNoTracking()
            .Where(l => l.NeedId != null && ids.Contains(l.NeedId.Value))
            .Join(db.StockDocuments.Where(d => d.IsActive), l => l.DocumentId, d => d.Id, (l, d) => new { NeedId = l.NeedId!.Value, d.Number, Draft = d.Status == DocStatus.Draft })
            .Distinct().ToListAsync(ct);
        var lendings = await db.Lendings.AsNoTracking()
            .Where(l => l.NeedId != null && ids.Contains(l.NeedId.Value))
            .Select(l => new { NeedId = l.NeedId!.Value, l.Number, Draft = l.Status == LendingStatus.Draft })
            .ToListAsync(ct);
        var orders = await db.PurchaseOrderNeeds.AsNoTracking()
            .Where(n => ids.Contains(n.NeedId))
            .Join(db.PurchaseOrderLines, n => n.PurchaseOrderLineId, l => l.Id, (n, l) => new { n.NeedId, l.PurchaseOrderId })
            .Join(db.PurchaseOrders, x => x.PurchaseOrderId, p => p.Id, (x, p) => new { x.NeedId, p.Number, Draft = false })
            .Distinct().ToListAsync(ct);

        return [.. issues.Concat(lendings).Concat(orders)
            .GroupBy(u => u.NeedId)
            .Select(g => new NeedUsage(
                g.Key, "المخزون",
                [.. g.Select(u => u.Number).Distinct().Order(StringComparer.Ordinal)],
                [.. g.Where(u => u.Draft).Select(u => u.Number).Distinct().Order(StringComparer.Ordinal)]))];
    }
#pragma warning restore AMS0002
}
