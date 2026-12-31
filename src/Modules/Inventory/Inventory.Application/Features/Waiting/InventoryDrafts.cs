using Inventory.Application.Features.Documents;
using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Drafts;

namespace Inventory.Application.Features.Waiting;

/// <summary>The drafts of kind 39 in the store: stock documents, purchase orders and lendings.</summary>
internal sealed class InventoryDrafts(InventoryDbContext db, IKitchenWarehouseReader kitchenWarehouses) : IDraftSource
{
#pragma warning disable AMS0002 // each draft is told to its maker alone, by the permissions of now (UnfinishedDraft)
    public async Task<IReadOnlyList<UnfinishedDraft>> GetAsync(DateTime madeBeforeUtc, CancellationToken ct = default)
    {
        var documents = await db.StockDocuments.AsNoTracking()
            .Where(d => d.Status == DocStatus.Draft && d.CreatedByEmployeeId != null && d.CreatedAtUtc < madeBeforeUtc)
            .Select(d => new { d.Id, d.DocType, d.IsReturn, d.IssueTo, d.ReceiptKind, MadeBy = d.CreatedByEmployeeId!.Value })
            .ToListAsync(ct);
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(o => o.Status == PurchaseOrderStatus.Draft && o.CreatedByEmployeeId != null && o.CreatedAtUtc < madeBeforeUtc)
            .Select(o => new { o.Id, ByKitchen = o.Source != PurchaseOrderSource.Manual, o.WarehouseId, MadeBy = o.CreatedByEmployeeId!.Value })
            .ToListAsync(ct);
        var lendings = await db.Lendings.AsNoTracking()
            .Where(l => l.Status == LendingStatus.Draft && l.CreatedAtUtc < madeBeforeUtc)
            .Select(l => new { l.Id, l.CreatedByEmployeeId })
            .ToListAsync(ct);
        IReadOnlyList<Guid> kitchens = orders.Count == 0 ? [] : await kitchenWarehouses.GetIdsAsync(ct);

        return
        [
            .. documents.Select(d => new UnfinishedDraft(d.Id, NameOf(d.DocType, d.IsReturn, d.IssueTo, d.ReceiptKind), d.MadeBy, [DocTypes.For(d.DocType).Submit])),
            .. orders.Select(o => new UnfinishedDraft(o.Id, "أمر شراء", o.MadeBy, FinishOrder(o.ByKitchen, kitchens.Contains(o.WarehouseId)))),
            .. lendings.Select(l => new UnfinishedDraft(l.Id, "إعارة", l.CreatedByEmployeeId, [InventoryPermissions.Lending.Manage])),
        ];
    }
#pragma warning restore AMS0002

    /// <summary>As the order's own page allows (<c>KitchenPurchaseOrderAccess</c>).</summary>
    private static string[] FinishOrder(bool raisedByKitchen, bool toKitchen) =>
    [
        InventoryPermissions.PurchaseOrders.Manage,
        .. raisedByKitchen ? [KitchenPermissions.MaterialRequests.Submit] : Array.Empty<string>(),
        .. toKitchen ? [KitchenPermissions.Purchases.Manage] : Array.Empty<string>(),
    ];

    /// <summary>The words of «الرئيسية», without its details: a reason may tell of an illness.</summary>
    private static string NameOf(DocType type, bool isReturn, IssueTo? issueTo, ReceiptKind? receiptKind) => (type, isReturn) switch
    {
        (DocType.StockIssue, true) => "مرتجع صرف",
        (DocType.StockIssue, _) => issueTo switch
        {
            IssueTo.Family => "صرف لأسرة",
            IssueTo.Sponsor => "صرف لكفيل",
            IssueTo.Kitchen => "صرف للمطبخ",
            _ => "صرف لاستخدام داخلي",
        },
        (DocType.PurchaseReceipt, true) => "مرتجع للمورد",
        (DocType.PurchaseReceipt, _) => receiptKind == ReceiptKind.Donation ? "استلام تبرع عيني" : "استلام مشتريات",
        (DocType.StockTransfer, _) => "تحويل أصناف",
        (DocType.StockAdjustment, _) => "تسوية مخزون",
        _ => "رصيد أول المدة",
    };
}
