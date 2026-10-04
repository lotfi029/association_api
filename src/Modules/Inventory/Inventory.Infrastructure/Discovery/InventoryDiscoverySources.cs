using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Inventory.Domain.Stock;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Discovery;

/// <summary>The Arabic name and the client path of each inventory document kind (the client's own words; the path is
/// the new IA's list tab, whose <c>?open=</c> opens the document).</summary>
internal static class InventoryDocumentText
{
    public static string KindAr(string kind) => kind switch
    {
        InventoryDocumentKinds.Receipt => "إذن استلام",
        InventoryDocumentKinds.Distribution => "إذن صرف لمستفيد",
        InventoryDocumentKinds.Transfer => "تحويل مخزني",
        InventoryDocumentKinds.Adjustment => "تسوية مخزنية",
        InventoryDocumentKinds.Return => "مرتجع",
        InventoryDocumentKinds.KitchenIssue => "إذن صرف للمطبخ",
        _ => "مستند مخزون",
    };

    public static string Link(string kind, Guid id) => kind switch
    {
        InventoryDocumentKinds.Receipt => $"/inventory/documents?tab=receipts&open={id}",
        InventoryDocumentKinds.Distribution => $"/inventory/documents?tab=distributions&open={id}",
        InventoryDocumentKinds.Transfer => $"/inventory/documents?tab=transfers&open={id}",
        InventoryDocumentKinds.Adjustment => $"/inventory/documents?tab=adjustments&open={id}",
        InventoryDocumentKinds.Return => $"/inventory/documents?tab=returns&open={id}",
        InventoryDocumentKinds.KitchenIssue => $"/inventory/kitchen-requests?tab=issues&open={id}",
        _ => "/inventory/documents",
    };
}

/// <summary>DA-2: Inventory's groups — products (<c>Inventory.Products.View</c>; SKU, Arabic and English names) and
/// document numbers of each kind the caller may read (<see cref="InventoryDocumentKinds.CanRead"/>), narrowed by the
/// warehouse scope exactly as each kind's own list.</summary>
internal sealed class InventorySearchSource(InventoryDbContext db, ICurrentUser currentUser, IWarehouseContext warehouseContext) : IGlobalSearchSource
{
    public async Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default)
    {
        string pattern = LikePattern.Contains(text)!;
        var groups = new List<SearchGroup>();

        if (currentUser.HasPermission(InventoryPermissions.Products.View))
        {
            List<SearchHit> products = await db.Products.AsNoTracking()
                .Where(p => EF.Functions.ILike(p.NameAr, pattern, LikePattern.EscapeChar)
                    || EF.Functions.ILike(p.Sku, pattern, LikePattern.EscapeChar)
                    || p.NameEn != null && EF.Functions.ILike(p.NameEn, pattern, LikePattern.EscapeChar))
                .OrderBy(p => p.NameAr).ThenBy(p => p.Id)
                .Take(take)
                .Select(p => new SearchHit(p.Id, p.NameAr, p.Sku, "product"))
                .ToListAsync(ct);
            if (products.Count > 0)
            {
                groups.Add(new SearchGroup("products", "الأصناف", products));
            }
        }

        var docs = new List<(DateTime At, SearchHit Hit)>();
        foreach (string kind in InventoryDocumentKinds.All.Where(k => InventoryDocumentKinds.CanRead(k, currentUser)))
        {
            docs.AddRange(await DocumentsAsync(kind, pattern, take, ct));
        }

        if (docs.Count > 0)
        {
            groups.Add(new SearchGroup("documents", "المستندات", docs.OrderByDescending(d => d.At).Take(take).Select(d => d.Hit).ToList()));
        }

        return groups;
    }

    private async Task<IReadOnlyList<(DateTime At, SearchHit Hit)>> DocumentsAsync(string kind, string pattern, int take, CancellationToken ct)
    {
        string kindAr = InventoryDocumentText.KindAr(kind);
        var rows = kind switch
        {
            InventoryDocumentKinds.Receipt => await db.StockReceipts.ApplyWarehouseScope(warehouseContext)
                .Where(d => EF.Functions.ILike(d.ReceiptNumber, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).Take(take).Select(d => new { d.Id, Number = d.ReceiptNumber, d.CreatedAtUtc }).ToListAsync(ct),
            InventoryDocumentKinds.Distribution => await db.Distributions.ApplyWarehouseScope(warehouseContext)
                .Where(d => EF.Functions.ILike(d.DistributionNumber, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).Take(take).Select(d => new { d.Id, Number = d.DistributionNumber, d.CreatedAtUtc }).ToListAsync(ct),
            InventoryDocumentKinds.Transfer => await db.StockTransfers.ApplyWarehouseScope(warehouseContext)
                .Where(d => EF.Functions.ILike(d.TransferNumber, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).Take(take).Select(d => new { d.Id, Number = d.TransferNumber, d.CreatedAtUtc }).ToListAsync(ct),
            InventoryDocumentKinds.Adjustment => await db.StockAdjustments.ApplyWarehouseScope(warehouseContext)
                .Where(d => EF.Functions.ILike(d.AdjustmentNumber, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).Take(take).Select(d => new { d.Id, Number = d.AdjustmentNumber, d.CreatedAtUtc }).ToListAsync(ct),
            InventoryDocumentKinds.Return => await db.StockReturns.ApplyWarehouseScope(warehouseContext)
                .Where(d => EF.Functions.ILike(d.ReturnNumber, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).Take(take).Select(d => new { d.Id, Number = d.ReturnNumber, d.CreatedAtUtc }).ToListAsync(ct),
            InventoryDocumentKinds.KitchenIssue => await db.KitchenIssues.ApplyWarehouseScope(warehouseContext)
                .Where(d => EF.Functions.ILike(d.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).Take(take).Select(d => new { d.Id, d.Number, d.CreatedAtUtc }).ToListAsync(ct),
            _ => [],
        };
        return rows.Select(r => (r.CreatedAtUtc, new SearchHit(r.Id, r.Number, kindAr, kind))).ToList();
    }
}

/// <summary>DA-3: Inventory's activity — the stock ledger (<c>StockTransactions</c>, insert-only), one event per source
/// document (its latest movement), only with <c>Inventory.Transactions.View</c> and only in the caller's warehouse scope.
/// A reversal movement reads as the document's cancellation.</summary>
internal sealed class InventoryActivitySource(InventoryDbContext db, ICurrentUser currentUser, IWarehouseContext warehouseContext) : IRecentActivitySource
{
    private static readonly Dictionary<string, string> KindOfSource = new()
    {
        ["StockReceipt"] = InventoryDocumentKinds.Receipt,
        ["Distribution"] = InventoryDocumentKinds.Distribution,
        ["StockTransfer"] = InventoryDocumentKinds.Transfer,
        ["StockAdjustment"] = InventoryDocumentKinds.Adjustment,
        ["StockReturn"] = InventoryDocumentKinds.Return,
        ["KitchenIssue"] = InventoryDocumentKinds.KitchenIssue,
    };

    public async Task<IReadOnlyList<ActivityEntry>> RecentAsync(int take, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(InventoryPermissions.Transactions.View))
        {
            return [];
        }

        // The latest movements (a document's lines are several rows), collapsed to one event per document.
        List<StockTransaction> recent = await db.StockTransactions.ApplyWarehouseScope(warehouseContext)
            .OrderByDescending(t => t.CreatedAtUtc).Take(take * 20)
            .ToListAsync(ct);
        var events = recent
            .GroupBy(t => (t.SourceDocumentType, t.SourceDocumentId, Reversal: t.ReversalOfTransactionId != null))
            .Select(g => g.First())
            .Take(take)
            .ToList();

        Dictionary<Guid, string> numbers = await NumbersAsync(events, ct);
        return events.Select(t =>
        {
            string kind = KindOfSource.GetValueOrDefault(t.SourceDocumentType, t.SourceDocumentType);
            string what = t.ReversalOfTransactionId != null ? "إلغاء" : "حركة مخزون من";
            string number = numbers.GetValueOrDefault(t.SourceDocumentId, string.Empty);
            return new ActivityEntry(t.CreatedAtUtc, t.EmployeeId, $"{what} {InventoryDocumentText.KindAr(kind)} {number}".TrimEnd(), InventoryDocumentText.Link(kind, t.SourceDocumentId));
        }).ToList();
    }

    private async Task<Dictionary<Guid, string>> NumbersAsync(List<StockTransaction> events, CancellationToken ct)
    {
        Guid[] Ids(string type) => events.Where(e => e.SourceDocumentType == type).Select(e => e.SourceDocumentId).Distinct().ToArray();
        var numbers = new Dictionary<Guid, string>();
        void Add(IEnumerable<(Guid Id, string Number)> rows)
        {
            foreach ((Guid id, string number) in rows)
            {
                numbers[id] = number;
            }
        }

        Guid[] receipts = Ids("StockReceipt");
        Add((await db.StockReceipts.ApplyWarehouseScope(warehouseContext).Where(d => receipts.Contains(d.Id)).Select(d => new { d.Id, d.ReceiptNumber }).ToListAsync(ct)).Select(d => (d.Id, d.ReceiptNumber)));
        Guid[] distributions = Ids("Distribution");
        Add((await db.Distributions.ApplyWarehouseScope(warehouseContext).Where(d => distributions.Contains(d.Id)).Select(d => new { d.Id, d.DistributionNumber }).ToListAsync(ct)).Select(d => (d.Id, d.DistributionNumber)));
        Guid[] transfers = Ids("StockTransfer");
        Add((await db.StockTransfers.ApplyWarehouseScope(warehouseContext).Where(d => transfers.Contains(d.Id)).Select(d => new { d.Id, d.TransferNumber }).ToListAsync(ct)).Select(d => (d.Id, d.TransferNumber)));
        Guid[] adjustments = Ids("StockAdjustment");
        Add((await db.StockAdjustments.ApplyWarehouseScope(warehouseContext).Where(d => adjustments.Contains(d.Id)).Select(d => new { d.Id, d.AdjustmentNumber }).ToListAsync(ct)).Select(d => (d.Id, d.AdjustmentNumber)));
        Guid[] returns = Ids("StockReturn");
        Add((await db.StockReturns.ApplyWarehouseScope(warehouseContext).Where(d => returns.Contains(d.Id)).Select(d => new { d.Id, d.ReturnNumber }).ToListAsync(ct)).Select(d => (d.Id, d.ReturnNumber)));
        Guid[] issues = Ids("KitchenIssue");
        Add((await db.KitchenIssues.ApplyWarehouseScope(warehouseContext).Where(d => issues.Contains(d.Id)).Select(d => new { d.Id, d.Number }).ToListAsync(ct)).Select(d => (d.Id, d.Number)));
        return numbers;
    }
}
