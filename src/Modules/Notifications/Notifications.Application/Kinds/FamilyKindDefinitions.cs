using BuildingBlocks;
using Notifications.Contracts.Kinds;
using Notifications.Domain;

namespace Notifications.Application.Kinds;

/// <summary>What the families wait for. The line below names the family only: never the need, the item, the amount or the illness.</summary>
internal sealed class FamilyKindDefinitions : IKindDefinitions
{
    public IEnumerable<KindDefinition> Kinds =>
    [
        new(FamilyKinds.NeedReadyToDeliver, NotificationModules.Families, n =>
            $"{ArabicCount.Of(n, "احتياج متاح", "احتياجان متاحان", "احتياجات متاحة", "احتياجًا متاحًا")} للتسليم")
        {
            ReceivedBy = ["Inventory.StockEntries.Submit", "Inventory.Lending.Manage"],
            RecordsDiffer = true,
        },
        new(FamilyKinds.MoneyNeedReadyToPay, NotificationModules.Families, n =>
            $"{ArabicCount.Of(n, "احتياج مالي", "احتياجان ماليان", "احتياجات مالية", "احتياجًا ماليًا")} بانتظار الصرف")
        {
            ReceivedBy = ["Finance.Transactions.Submit"],
            AlsoNeeds = ["Beneficiaries.Needs.ViewMoney"],
        },
        new(FamilyKinds.NeedDate, NotificationModules.Families, (n, stage, _) => stage == Stage.Late ? $"تأخر تلبية {Needs(n)}" : $"اقتراب موعد {Needs(n)}")
        {
            ReceivedBy = ["Inventory.Beneficiaries.Update"],
        },
        new(FamilyKinds.UnfinishedResearch, NotificationModules.Families, n =>
            $"{ArabicCount.Of(n, "بحث اجتماعي", "بحثان اجتماعيان", "أبحاث اجتماعية", "بحثًا اجتماعيًا")} بانتظار الإكمال")
        {
            ReceivedBy = ["Inventory.Beneficiaries.Update"],
        },
    ];

    private static string Needs(int n) => ArabicCount.Of(n, "احتياج", "احتياجين", "احتياجات", "احتياجًا");
}
