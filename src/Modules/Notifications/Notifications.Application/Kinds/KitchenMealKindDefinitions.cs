using BuildingBlocks;
using Notifications.Contracts.Kinds;

namespace Notifications.Application.Kinds;

/// <summary>The kitchen's meals and purchases (association_docs#301).</summary>
internal sealed class KitchenMealKindDefinitions : IKindDefinitions
{
    private const string BuyMaterials = "Kitchen.MaterialRequests.Submit";
    private const string HandOut = "Kitchen.MealDistributions.Confirm";

    public IEnumerable<KindDefinition> Kinds =>
    [
        new(KitchenKinds.MealsNearExpiry, NotificationModules.Kitchen, n =>
            $"قرب انتهاء صلاحية {ArabicCount.Of(n, "دفعة وجبات", "دفعتي وجبات", "دفعات وجبات", "دفعة وجبات")}")
        {
            ReceivedBy = [HandOut, "Kitchen.MealWaste.Create"],
        },
        new(KitchenKinds.MealsWasted, NotificationModules.Kitchen, n =>
            $"تسجيل {ArabicCount.Of(n, "دفعة وجبات", "دفعتي وجبات", "دفعات وجبات", "دفعة وجبات")} هدرًا لانتهاء الصلاحية")
        {
            OnlyInforms = true,
            ReceivedBy = [HandOut, "Kitchen.MealWaste.Create"],
        },
        new(KitchenKinds.OrderToConfirm, NotificationModules.Kitchen, n => $"{Orders(n)} بانتظار التأكيد")
        {
            ReceivedBy = [BuyMaterials, "Kitchen.Purchases.Manage"],
        },
        new(KitchenKinds.OrderToReceive, NotificationModules.Kitchen, n => $"{Orders(n)} بانتظار الاستلام")
        {
            ReceivedBy = ["Kitchen.Purchases.Receive"],
        },
        new(KitchenKinds.MealsToHandOut, NotificationModules.Kitchen, n =>
            $"{ArabicCount.Of(n, "إذن صرف وجبات", "إذنا صرف وجبات", "أذون صرف وجبات", "إذن صرف وجبات")} بانتظار الصرف")
        {
            ReceivedBy = [HandOut],
        },
        new(KitchenKinds.LinePurchaseCancelledOrShort, NotificationModules.Kitchen, n =>
            $"إلغاء أو نقص في شراء مواد {ArabicCount.Of(n, "بند إنتاج", "بندي إنتاج", "بنود إنتاج", "بند إنتاج")}")
        {
            ReceivedBy = [BuyMaterials],
        },
    ];

    private static string Orders(int n) => ArabicCount.Of(n, "أمر شراء للمطبخ", "أمرا شراء للمطبخ", "أوامر شراء للمطبخ", "أمر شراء للمطبخ");
}
