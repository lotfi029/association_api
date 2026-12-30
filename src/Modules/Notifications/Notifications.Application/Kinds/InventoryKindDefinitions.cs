using BuildingBlocks;
using Notifications.Contracts.Kinds;

namespace Notifications.Application.Kinds;

internal sealed class InventoryKindDefinitions : IKindDefinitions
{
    public IEnumerable<KindDefinition> Kinds =>
    [
        new(InventoryKinds.LowStock, NotificationModules.Inventory, n => $"{ArabicCount.Of(n, "صنف", "صنفان", "أصناف", "صنفًا")} تحت حد الطلب"),
    ];
}
