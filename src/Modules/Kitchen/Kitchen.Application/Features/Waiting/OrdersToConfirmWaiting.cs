using Inventory.Contracts;
using Kitchen.Application.Features.Home;
using Kitchen.Contracts;
using Kitchen.Infrastructure;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Kitchen.Application.Features.Waiting;

/// <summary>Kind 25: the kitchen's draft orders that waited longer than the days of the setting, by the rule of its home
/// (<see cref="KitchenOrders"/>). Confirmed, cancelled or deleted, it waits no more.</summary>
internal sealed class OrdersToConfirmWaiting(KitchenDbContext db, IPurchaseOrderDirectory purchaseOrders, TimeProvider time) : IWaitingSource
{
    private static readonly string[] MayAct = [KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage];

    public IReadOnlyList<int> Kinds => [KitchenKinds.OrderToConfirm];

    public bool IsMorning => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        KitchenNumbers numbers = await KitchenNumbers.ReadAsync(db, ct);
        DateTime now = time.GetUtcNow().UtcDateTime;
        return
        [
            .. (await purchaseOrders.ListOpenForKitchenAsync(ct)).Where(o => KitchenOrders.WaitsTooLong(o, now, numbers))
                .Select(o => new WaitingRecord(KitchenKinds.OrderToConfirm, o.Id, o.Number, MayAct)),
        ];
    }
}
