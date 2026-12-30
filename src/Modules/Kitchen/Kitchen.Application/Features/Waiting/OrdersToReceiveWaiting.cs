using Inventory.Contracts;
using Kitchen.Application.Features.Home;
using Kitchen.Contracts;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;

namespace Kitchen.Application.Features.Waiting;

/// <summary>Kind 26: the kitchen's confirmed orders, from the moment they are confirmed until all of them came, by the rule of its home
/// (<see cref="KitchenOrders"/>).</summary>
internal sealed class OrdersToReceiveWaiting(IPurchaseOrderDirectory purchaseOrders) : IWaitingSource
{
    public IReadOnlyList<int> Kinds => [KitchenKinds.OrderToReceive];

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default) =>
    [
        .. (await purchaseOrders.ListOpenForKitchenAsync(ct)).Where(KitchenOrders.ToReceive)
            .Select(o => new WaitingRecord(KitchenKinds.OrderToReceive, o.Id, o.Number, [KitchenPermissions.Purchases.Receive])),
    ];
}
