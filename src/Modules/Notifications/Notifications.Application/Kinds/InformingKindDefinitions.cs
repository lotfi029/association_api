using Notifications.Contracts.Kinds;

namespace Notifications.Application.Kinds;

/// <summary>Kind 16, which only informs: a purchase order was received, told to the person who made it.</summary>
internal sealed class InformingKindDefinitions : IKindDefinitions
{
    public IEnumerable<KindDefinition> Kinds =>
    [
        // In the order of PurchaseOrderReceivedWaiting's texts.
        new(InventoryKinds.PurchaseOrderReceived, NotificationModules.Inventory, ["تم استلام أمر الشراء", "تم استلام جزء من أمر الشراء"]) { OnlyInforms = true },
    ];
}
