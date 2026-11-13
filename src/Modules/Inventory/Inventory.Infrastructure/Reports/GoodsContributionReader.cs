using Inventory.Contracts;
using Inventory.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Reports;

/// <summary>
/// INV3 P5: <see cref="IGoodsContributionReader"/> - Donation purchase receipts net of their returns, per supplier, in a
/// posting-date range. Value = Σ the line amounts (a return subtracts its own).
/// <para><b>AMS0002-exempt (non-handler list, per method):</b> an org-wide read for another module about the given donors
/// only - Inventory holds no scope of the caller there, and only counts and money per supplier leave.</para>
/// </summary>
internal sealed class GoodsContributionReader(InventoryDbContext db) : IGoodsContributionReader
{
#pragma warning disable AMS0002 // org-wide totals per donor for another module; see class doc comment
    public async Task<IReadOnlyList<GoodsContribution>> GetBySupplierAsync(
        IReadOnlyCollection<Guid> supplierIds, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        if (supplierIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. supplierIds.Distinct()];
        IQueryable<StockDocument> docs = db.StockDocuments.AsNoTracking()
            .Where(d => d.IsActive && d.DocType == DocType.PurchaseReceipt && d.Status == DocStatus.Submitted && d.SupplierId != null && ids.Contains(d.SupplierId.Value)
                && (!d.IsReturn && d.ReceiptKind == ReceiptKind.Donation
                    || d.IsReturn && db.StockDocuments.Any(o => o.Id == d.ReturnAgainstId && o.ReceiptKind == ReceiptKind.Donation)));
        if (from is { } f)
        {
            docs = docs.Where(d => d.PostingDate >= f);
        }

        if (to is { } t)
        {
            docs = docs.Where(d => d.PostingDate <= t);
        }

        var rows = await docs.Select(d => new
        {
            SupplierId = d.SupplierId!.Value,
            d.IsReturn,
            Amount = db.StockDocumentItems.Where(l => l.DocumentId == d.Id).Sum(l => (decimal?)l.Amount) ?? 0,
        }).ToListAsync(ct);
        return [.. rows.GroupBy(r => r.SupplierId)
            .Select(g => new GoodsContribution(g.Key, g.Count(r => !r.IsReturn), g.Sum(r => r.IsReturn ? -r.Amount : r.Amount)))
            .OrderBy(c => c.SupplierId)];
    }
#pragma warning restore AMS0002
}
