using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Stock;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Discovery;

/// <summary>INV3: the Arabic name of each document type and voucher type, and the web link of a document.</summary>
internal static class InventoryDocumentText
{
    public static string TypeAr(DocType type, bool isReturn, ReceiptKind? kind) => (type, isReturn, kind) switch
    {
        (DocType.OpeningBalance, _, _) => "رصيد أول المدة",
        (DocType.PurchaseReceipt, true, _) => "مرتجع للمورد",
        (DocType.PurchaseReceipt, false, ReceiptKind.Donation) => "استلام تبرع عيني",
        (DocType.PurchaseReceipt, false, _) => "استلام مشتريات",
        (DocType.StockIssue, true, _) => "مرتجع صرف",
        (DocType.StockIssue, false, _) => "صرف",
        (DocType.StockTransfer, _, _) => "تحويل بين المخازن",
        (DocType.StockAdjustment, _, _) => "تسوية مخزون",
        _ => "مستند مخزون",
    };

    public static string VoucherAr(VoucherType type) => type switch
    {
        VoucherType.OpeningBalance => "رصيد أول المدة",
        VoucherType.PurchaseReceipt => "استلام",
        VoucherType.StockIssue => "صرف",
        VoucherType.StockTransfer => "تحويل",
        VoucherType.StockAdjustment => "تسوية",
        VoucherType.LendingOut => "تسليم عهدة",
        VoucherType.LendingReturn => "إرجاع عهدة",
        VoucherType.Retirement => "تكهين",
        VoucherType.Found => "عُثر عليه",
        _ => "حركة مخزون",
    };

    public static string DocumentLink(Guid id) => $"/inventory/documents/{id}";
}

internal sealed class InventorySearchSource(InventoryDbContext db, ICurrentUser currentUser, IWarehouseContext warehouseContext) : IGlobalSearchSource
{
    public async Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default)
    {
        string pattern = LikePattern.Contains(text)!;
        var groups = new List<SearchGroup>();

        if (currentUser.HasPermission(InventoryPermissions.Products.View))
        {
            List<SearchHit> items = await db.Items.AsNoTracking()
                .Where(p => EF.Functions.ILike(p.NameAr, pattern, LikePattern.EscapeChar) || EF.Functions.ILike(p.Code, pattern, LikePattern.EscapeChar))
                .OrderBy(p => p.NameAr).ThenBy(p => p.Id)
                .Take(take)
                .Select(p => new SearchHit(p.Id, p.NameAr, p.Code, "item"))
                .ToListAsync(ct);
            if (items.Count > 0)
            {
                groups.Add(new SearchGroup("items", "الأصناف", items));
            }
        }

        if (currentUser.HasPermission(InventoryPermissions.StockEntries.View) || currentUser.HasPermission(InventoryPermissions.StockCounts.View))
        {
            var docs = await db.StockDocuments.ApplyWarehouseScope(warehouseContext)
                .Where(d => d.IsActive && EF.Functions.ILike(d.Number, pattern, LikePattern.EscapeChar))
                .OrderByDescending(d => d.CreatedAtUtc).ThenByDescending(d => d.Id).Take(take)
                .Select(d => new { d.Id, d.Number, d.DocType, d.IsReturn, d.ReceiptKind }).ToListAsync(ct);
            if (docs.Count > 0)
            {
                groups.Add(new SearchGroup("documents", "المستندات",
                    [.. docs.Select(d => new SearchHit(d.Id, d.Number, InventoryDocumentText.TypeAr(d.DocType, d.IsReturn, d.ReceiptKind), "stock-document"))]));
            }
        }

        return groups;
    }
}

internal sealed class InventoryActivitySource(InventoryDbContext db, ICurrentUser currentUser, IWarehouseContext warehouseContext) : IRecentActivitySource
{
    public async Task<IReadOnlyList<ActivityEntry>> RecentAsync(int take, CancellationToken ct = default)
    {
        if (!currentUser.HasPermission(InventoryPermissions.Transactions.View))
        {
            return [];
        }

        // The latest ledger rows (a document's lines are several rows), collapsed to one event per voucher.
        List<StockLedgerEntry> recent = await db.StockLedgerEntries.ApplyWarehouseScope(warehouseContext)
            .OrderByDescending(t => t.CreatedAtUtc).ThenByDescending(t => t.Id).Take(take * 20)
            .ToListAsync(ct);
        return [.. recent
            .GroupBy(t => (t.VoucherType, t.VoucherId, t.IsReversal))
            .Select(g => g.First())
            .Take(take)
            .Select(t => new ActivityEntry(
                t.CreatedAtUtc, t.EmployeeId,
                $"{(t.IsReversal ? "إلغاء" : "حركة")} {InventoryDocumentText.VoucherAr(t.VoucherType)} {t.VoucherNo}".TrimEnd(),
                t.VoucherType <= VoucherType.StockAdjustment ? InventoryDocumentText.DocumentLink(t.VoucherId) : "/inventory/lending"))];
    }
}
