using BuildingBlocks;
using Notifications.Contracts.Kinds;
using Notifications.Domain;

namespace Notifications.Application.Kinds;

internal sealed class InventoryKindDefinitions : IKindDefinitions
{
    public IEnumerable<KindDefinition> Kinds =>
    [
        new(InventoryKinds.LowStock, NotificationModules.Inventory, n => $"{ArabicCount.Of(n, "صنف", "صنفان", "أصناف", "صنفًا")} تحت حد الطلب")
        {
            ReceivedBy = ["Inventory.PurchaseOrders.Manage"],
        },
        new(InventoryKinds.TransferToReceive, NotificationModules.Inventory, n =>
            $"{ArabicCount.Of(n, "تحويل", "تحويلان", "تحويلات", "تحويلًا")} في الطريق بانتظار الاستلام")
        {
            ReceivedBy = ["Inventory.StockEntries.Receive", "Kitchen.Deliveries.Receive"], // the second for a transfer to a kitchen only
            RecordsDiffer = true,
        },
        new(InventoryKinds.LoanReturn, NotificationModules.Inventory, (n, stage, days) =>
            stage == Stage.Late ? $"تأخر إرجاع {ReturnedLoans(n)}" : $"موعد إرجاع {ReturnedLoans(n)} {DaysText.Within(days)}")
        {
            ReceivedBy = ["Inventory.Lending.Manage"],
        },
        new(InventoryKinds.OpenLoanFollowUp, NotificationModules.Inventory, n =>
            $"{ArabicCount.Of(n, "إعارة مفتوحة", "إعارتان مفتوحتان", "إعارات مفتوحة", "إعارة مفتوحة")} بانتظار المتابعة")
        {
            ReceivedBy = ["Inventory.Lending.Manage"],
        },
        new(InventoryKinds.PurchaseOrderDelivery, NotificationModules.Inventory, (n, stage, _) =>
            stage == Stage.Late ? $"تأخر توريد {DeliveredOrders(n)}" : $"موعد توريد {DeliveredOrders(n)} اليوم")
        {
            ReceivedBy = ["Inventory.PurchaseOrders.Manage"],
        },
        new(InventoryKinds.RetirementToCarryOut, NotificationModules.Inventory, n =>
            $"{ArabicCount.Of(n, "طلب تكهين", "طلبا تكهين", "طلبات تكهين", "طلب تكهين")} بانتظار التنفيذ")
        {
            ReceivedBy = ["Inventory.Retirement.Request"],
        },
        // It only informs, who made the order. In the order of PurchaseOrderReceivedWaiting's texts.
        new(InventoryKinds.PurchaseOrderReceived, NotificationModules.Inventory, ["تم استلام أمر الشراء", "تم استلام جزء من أمر الشراء"]) { OnlyInforms = true },
        // It only informs. In the order of HolderDepartedWaiting's texts.
        new(InventoryKinds.HolderDiedOrLeft, NotificationModules.Inventory, ["وفاة فرد لديه عهدة", "مغادرة فرد لديه عهدة"])
        {
            ReceivedBy = ["Inventory.Lending.Manage"],
            OnlyInforms = true,
        },
    ];

    private static string DeliveredOrders(int n) => ArabicCount.Of(n, "أمر شراء", "أمري شراء", "أوامر شراء", "أمر شراء");

    private static string ReturnedLoans(int n) => ArabicCount.Of(n, "إعارة", "إعارتين", "إعارات", "إعارة");
}
