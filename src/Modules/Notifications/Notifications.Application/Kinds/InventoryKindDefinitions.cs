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
    ];

    private static string ReturnedLoans(int n) => ArabicCount.Of(n, "إعارة", "إعارتين", "إعارات", "إعارة");
}
