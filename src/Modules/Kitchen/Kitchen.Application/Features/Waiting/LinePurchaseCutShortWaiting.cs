using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Kitchen.Application.Features.Waiting;

/// <summary>Kind 28: the lines whose order was cancelled or came short (<c>ProductionLine.PurchaseCutShortAtUtc</c>), while something still has
/// to be bought for them. Ordered again, covered by the store, started, cancelled or deleted, a line waits no more.</summary>
internal sealed class LinePurchaseCutShortWaiting(
    KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [KitchenKinds.LinePurchaseCancelledOrShort];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        var lines = await db.ProductionLines.AsNoTracking()
            .Where(l => l.PurchaseCutShortAtUtc != null && l.Status == ProductionLineStatus.AwaitingMaterials)
            .Join(db.Meals, l => l.MealId, m => m.Id, (l, m) => new { l.Id, NameAr = l.NameAr ?? m.NameAr }).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return []; // the supply picture below reads every open line
        }

        Dictionary<Guid, LineSupplyState> states = await LineReadiness.AllocateAsync(db, stock, purchaseOrders, null, ct);
        return
        [
            .. lines.Where(l => states.GetValueOrDefault(l.Id)?.HasToBuy == true)
                .Select(l => new WaitingRecord(
                    KitchenKinds.LinePurchaseCancelledOrShort, l.Id, l.NameAr, [KitchenPermissions.MaterialRequests.Submit])),
        ];
    }
}
