using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Inventory.Domain.Enums;
using Inventory.Domain.Stock;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Discovery;

/// <summary>INV2-S4: the Arabic name and the client path of a stock entry (by purpose) or a stock count - the client's own
/// words; the path is the document's own page.</summary>
internal static class InventoryDocumentText
{
    public static string PurposeAr(StockEntryPurpose purpose) => purpose switch
    {
        StockEntryPurpose.Donation => "استلام تبرع",
        StockEntryPurpose.Purchase => "استلام مشتريات",
        StockEntryPurpose.FamilyReturn => "مرتجع من مستفيد",
        StockEntryPurpose.KitchenReturn => "مرتجع من المطبخ",
        StockEntryPurpose.Family => "صرف لمستفيد",
        StockEntryPurpose.Kitchen => "صرف للمطبخ",
        StockEntryPurpose.SupplierReturn => "مرتجع لمورد",
        StockEntryPurpose.InternalUse => "استهلاك داخلي",
        StockEntryPurpose.Loss => "فاقد وتالف",
        StockEntryPurpose.Transfer => "تحويل مخزني",
        _ => "حركة مخزون",
    };

    public const string CountAr = "جرد مخزني";

    public static string EntryLink(Guid id) => $"/inventory/stock-entries/{id}";

    public static string CountLink(Guid id) => $"/inventory/stock-counts/{id}";
}

/// <summary>DA-2: Inventory's groups — products (<c>Inventory.Products.View</c>; SKU and the Arabic name) and
/// document numbers of each kind the caller may read (stock entries and counts), narrowed by the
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
                    || EF.Functions.ILike(p.Sku, pattern, LikePattern.EscapeChar))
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
        if (currentUser.HasPermission(InventoryPermissions.StockEntries.View) || currentUser.HasPermission(KitchenPermissions.Store.View))
        {
            var entries = await db.StockEntries.ApplyWarehouseScope(warehouseContext)
                .Where(d => d.IsActive && EF.Functions.ILike(d.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).Take(take).Select(d => new { d.Id, d.Number, d.Purpose, d.CreatedAtUtc }).ToListAsync(ct);
            docs.AddRange(entries.Select(r => (r.CreatedAtUtc, new SearchHit(r.Id, r.Number, InventoryDocumentText.PurposeAr(r.Purpose), "stock-entry"))));
        }

        if (currentUser.HasPermission(InventoryPermissions.StockCounts.View) || currentUser.HasPermission(KitchenPermissions.Store.View))
        {
            var counts = await db.StockCounts.ApplyWarehouseScope(warehouseContext)
                .Where(d => d.IsActive && EF.Functions.ILike(d.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).Take(take).Select(d => new { d.Id, d.Number, d.CreatedAtUtc }).ToListAsync(ct);
            docs.AddRange(counts.Select(r => (r.CreatedAtUtc, new SearchHit(r.Id, r.Number, InventoryDocumentText.CountAr, "stock-count"))));
        }

        if (docs.Count > 0)
        {
            groups.Add(new SearchGroup("documents", "المستندات", docs.OrderByDescending(d => d.At).Take(take).Select(d => d.Hit).ToList()));
        }

        return groups;
    }
}

/// <summary>DA-3: Inventory's activity — the stock ledger (<c>StockTransactions</c>, insert-only), one event per source
/// document (its latest movement), only with <c>Inventory.Transactions.View</c> and only in the caller's warehouse scope.
/// A reversal movement reads as the document's cancellation.</summary>
internal sealed class InventoryActivitySource(InventoryDbContext db, ICurrentUser currentUser, IWarehouseContext warehouseContext) : IRecentActivitySource
{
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

        Guid[] entryIds = [.. events.Where(e => e.SourceDocumentType == StockEntryLedger.SourceDocumentType).Select(e => e.SourceDocumentId).Distinct()];
        Guid[] countIds = [.. events.Where(e => e.SourceDocumentType == StockEntryLedger.CountSourceDocumentType).Select(e => e.SourceDocumentId).Distinct()];
        var entries = (await db.StockEntries.ApplyWarehouseScope(warehouseContext).Where(d => entryIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Number, d.Purpose }).ToListAsync(ct)).ToDictionary(d => d.Id);
        var counts = (await db.StockCounts.ApplyWarehouseScope(warehouseContext).Where(d => countIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Number }).ToListAsync(ct)).ToDictionary(d => d.Id);

        return events.Select(t =>
        {
            bool count = t.SourceDocumentType == StockEntryLedger.CountSourceDocumentType;
            string what = t.ReversalOfTransactionId != null ? "إلغاء" : "حركة مخزون من";
            // Review S4 K-4: lending, retirement and other ledger sources stay listed, with the generic label.
            bool entry = t.SourceDocumentType == StockEntryLedger.SourceDocumentType;
            string kindAr = count ? InventoryDocumentText.CountAr
                : entry && entries.TryGetValue(t.SourceDocumentId, out var e) ? InventoryDocumentText.PurposeAr(e.Purpose) : "مستند مخزون";
            string number = count ? counts.GetValueOrDefault(t.SourceDocumentId)?.Number ?? string.Empty
                : entries.GetValueOrDefault(t.SourceDocumentId)?.Number ?? string.Empty;
            string link = count ? InventoryDocumentText.CountLink(t.SourceDocumentId)
                : entry ? InventoryDocumentText.EntryLink(t.SourceDocumentId) : "/inventory";
            return new ActivityEntry(t.CreatedAtUtc, t.EmployeeId, $"{what} {kindAr} {number}".TrimEnd(), link);
        }).ToList();
    }
}
