using Inventory.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>INV-FIX-7/R7. Per batch, how much of a product a FromBeneficiary return's own source
/// distribution issued, minus what has already come back against it - so a return follows what
/// was actually distributed rather than crediting the whole returned quantity to an arbitrary
/// batch (D1's own donor attribution would otherwise be silently wrong).</summary>
internal static class ReturnableBatchResolver
{
    /// <summary>AMS0002-exempt (a plain static helper, not a CQRS handler, matching
    /// <c>StockEngine</c>/<c>StockTransactionWriter</c>'s own precedent): every caller reaches this
    /// only after its own <c>HandleAsync</c> already scope-checked the return's own warehouse via
    /// <c>WarehouseScopeGuard</c> - this method reads <c>StockReturns</c>/<c>Distributions</c>
    /// (through <c>DistributionItems</c>, not itself a watched type) filtered by a SPECIFIC,
    /// already-validated <c>sourceDistributionId</c>, never by warehouse.</summary>
#pragma warning disable AMS0002 // warehouse already scope-checked by the only caller's HandleAsync - see doc comment
    public static async Task<List<ReturnableBatch>> GetReturnableBatchesAsync(
        InventoryDbContext db, Guid sourceDistributionId, Guid productId, CancellationToken ct)
    {
        List<ReturnableBatch> issued = await db.DistributionItems
            .Where(i => i.DistributionId == sourceDistributionId && i.ProductId == productId)
            .GroupBy(i => i.BatchId)
            .Select(g => new ReturnableBatch(g.Key, g.Sum(i => i.Quantity), g.Max(i => i.CreatedAtUtc), 0))
            .ToListAsync(ct);

        if (issued.Count == 0)
        {
            return issued;
        }

        var alreadyReturned = (await db.StockReturnItems
            .Where(i => i.ProductId == productId)
            .Join(
                db.StockReturns.Where(r => r.SourceDistributionId == sourceDistributionId
                    && r.Direction == ReturnDirection.FromBeneficiary
                    && (r.Status == ReturnStatus.Draft || r.Status == ReturnStatus.Confirmed)),
                i => i.ReturnId, r => r.Id, (i, r) => new { i.BatchId, i.Quantity })
            .ToListAsync(ct))
            .GroupBy(x => x.BatchId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        return [.. issued.Select(b => b with { Remaining = b.Issued - alreadyReturned.GetValueOrDefault(b.BatchId) })];
    }
#pragma warning restore AMS0002
}

/// <summary>Per batch: how much a source distribution issued, when it was last drawn from (for
/// latest-issued-first / last-in-first-back ordering), and how much remains returnable.</summary>
internal sealed record ReturnableBatch(Guid BatchId, decimal Issued, DateTime LastIssuedAtUtc, decimal Remaining);
