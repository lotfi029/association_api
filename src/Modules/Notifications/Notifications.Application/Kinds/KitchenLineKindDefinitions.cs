using BuildingBlocks;
using Notifications.Contracts.Kinds;

namespace Notifications.Application.Kinds;

/// <summary>The kitchen's production lines (association_docs#300).</summary>
internal sealed class KitchenLineKindDefinitions : IKindDefinitions
{
    public IEnumerable<KindDefinition> Kinds =>
    [
        new(KitchenKinds.LineShortOfMaterials, NotificationModules.Kitchen, n => $"{Lines(n)} بلا مواد كافية")
        {
            ReceivedBy = ["Kitchen.MaterialRequests.Submit"],
        },
        new(KitchenKinds.LineReadyToStart, NotificationModules.Kitchen, n => $"{Lines(n)} بانتظار بدء الإنتاج")
        {
            ReceivedBy = ["Kitchen.Production.Produce"],
        },
        new(KitchenKinds.LineToFinish, NotificationModules.Kitchen, n => $"{Lines(n)} بانتظار إنهاء الإنتاج")
        {
            ReceivedBy = ["Kitchen.Production.Produce"],
        },
        new(KitchenKinds.LeftoversToReturn, NotificationModules.Kitchen, n =>
            $"مواد متبقية من {ArabicCount.Of(n, "بند إنتاج", "بندي إنتاج", "بنود إنتاج", "بند إنتاج")} لم تُرجع")
        {
            ReceivedBy = ["Kitchen.Production.Produce"],
        },
    ];

    private static string Lines(int n) => ArabicCount.Of(n, "بند إنتاج", "بندا إنتاج", "بنود إنتاج", "بند إنتاج");
}
