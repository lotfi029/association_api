namespace Notifications.Contracts.Kinds;

/// <summary>The kinds of «المطبخ», by their numbers in the owner's list (association_docs#281, #292). A number is stored and is
/// what the web knows the kind by: it never changes.</summary>
public static class KitchenKinds
{
    /// <summary>«قرب انتهاء صلاحية دفعة وجبات»; the record is the meal batch.</summary>
    public const int MealsNearExpiry = 19;

    /// <summary>«تسجيل دفعة وجبات هدرًا لانتهاء الصلاحية»; it only informs; the record is the meal batch.</summary>
    public const int MealsWasted = 20;

    /// <summary>«بند إنتاج بلا مواد كافية»; the record is the production line.</summary>
    public const int LineShortOfMaterials = 21;

    /// <summary>«بند إنتاج بانتظار بدء الإنتاج»; the record is the production line.</summary>
    public const int LineReadyToStart = 22;

    /// <summary>«بند إنتاج بانتظار إنهاء الإنتاج»; the record is the production line.</summary>
    public const int LineToFinish = 23;

    /// <summary>«مواد متبقية من بند إنتاج لم تُرجع»; the record is the production line.</summary>
    public const int LeftoversToReturn = 24;

    /// <summary>«أمر شراء للمطبخ بانتظار التأكيد»; the record is the purchase order.</summary>
    public const int OrderToConfirm = 25;

    /// <summary>«أمر شراء للمطبخ بانتظار الاستلام»; the record is the purchase order.</summary>
    public const int OrderToReceive = 26;

    /// <summary>«إذن صرف وجبات بانتظار الصرف»; the record is the meal distribution.</summary>
    public const int MealsToHandOut = 27;

    /// <summary>«إلغاء أو نقص في شراء مواد بند إنتاج»; the record is the production line.</summary>
    public const int LinePurchaseCancelledOrShort = 28;
}
