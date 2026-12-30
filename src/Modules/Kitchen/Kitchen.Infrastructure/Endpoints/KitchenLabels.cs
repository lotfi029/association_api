using BuildingBlocks;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2: the Arabic words for the kitchen statuses that server-built text shows (activity feed, CSV). The kitchen web
/// plan copies them into its registry - an Arabic label change updates both repos (the CSV-1 rule).</summary>
internal static class KitchenLabels
{
    private static readonly Dictionary<string, string> LineStatus = new()
    {
        ["Draft"] = "مسودة",
        ["AwaitingMaterials"] = "بانتظار المواد",
        ["AwaitingPurchase"] = "بانتظار الشراء",
        ["MaterialsRejected"] = "رُفضت المواد",
        ["Ready"] = "جاهز للإنتاج",
        ["InProduction"] = "قيد الإنتاج",
        ["PartiallyProduced"] = "أُنتج جزئيًا",
        ["ToClose"] = "بانتظار الإغلاق",
        ["Produced"] = "مكتمل الإنتاج",
        ["ClosedShort"] = "أُغلق ناقصًا",
        ["Cancelled"] = "ملغى",
    };

    public static string Line(string status) => LineStatus.GetValueOrDefault(status, status);

    // KL (2026-12-05): the kitchen home - the recipient groups and the insight / decision sentences. Twins of web
    // `util/enum-labels.ts` (`kitchenRecipient`) and the home page's copy; a word changed here changes there.
    private static readonly Dictionary<string, string> RecipientKind = new()
    {
        ["Beneficiaries"] = "أسر",
        ["Bulk"] = "عام", // KLF: was «بالجملة»; the Destination group was removed
        ["Sponsor"] = "كفلاء",
        ["Other"] = "أخرى",
    };

    public static string Recipient(string mode) => RecipientKind.GetValueOrDefault(mode, mode);

    public const string InsightExpiring = "{0} دفعة وجبات تنتهي صلاحيتها خلال {2} ({1} وجبة).";
    public const string InsightCostAbove = "تكلفة الوجبة في الفترة {0} ج.م، أعلى من المستهدف {1} ج.م بنسبة {2}%.";
    public const string InsightCostBelow = "تكلفة الوجبة في الفترة {0} ج.م، ضمن المستهدف {1} ج.م.";
    public const string InsightProductionUp = "إنتاج اليوم أعلى بنسبة {0}% من نفس اليوم الأسبوع الماضي.";
    public const string InsightProductionDown = "إنتاج اليوم أقل بنسبة {0}% من نفس اليوم الأسبوع الماضي.";

    public const string DecisionMealsExpiringTitle = "وجبات تنتهي صلاحيتها قريبًا";
    public const string DecisionMealsExpiringDetail = "{0} وجبة من {1} في الدفعة {2} تنتهي صلاحيتها {3}. توزَّع أم تُسجَّل هالكًا؟";
    public const string DecisionLineMissingTitle = "بند ينقصه مواد";
    public const string DecisionLineMissingDetail = "البند {0} ({1}) مخطط له {2} وما زال بانتظار المواد. هل تنشئ أمر شراء؟";
    public const string DecisionPoDraftTitle = "أمر شراء بانتظار التأكيد";
    public const string DecisionPoDraftDetail = "أمر الشراء {0} مسودة منذ {1} يومًا ولم يُؤكَّد بعد.";
    public const string DecisionPoReceiveTitle = "أمر شراء جاهز للاستلام";
    public const string DecisionPoReceiveDetail = "أمر الشراء {0} مُرسل للمورد منذ {1}. هل وصلت البضاعة؟";
    public const string DecisionLineFinishTitle = "بند أُنتج ولم يُنهَ";
    public const string DecisionWithinHours = "خلال {0} ساعة";
    public const string DecisionLineFinishDetail = "البند {0} ({1}) قيد الإنتاج منذ {2}. هل انتهى الإنتاج؟";
    public const string DecisionLeftoversTitle = "مواد متبقية على بند مغلق";
    public const string DecisionLeftoversDetail = "البند {0} ما زال يحتفظ بـ {1} صنف. أرجعها للمخزن.";

    // KDR (2026-12-11): «تقارير المطبخ» - the period notes. Latin digits, formatted with the invariant culture.
    public const string NoteLateLines = "{0} بند إنتاج تجاوز تاريخه المخطط ولم يُنهَ.";
    public const string NoteExpiredMeals = "{0} وجبة انتهت صلاحيتها ولم تُسجَّل هالكًا.";
    public const string NoteDraftPurchases = "{0} أمر شراء مسودة منذ أكثر من {1} ولم يُؤكَّد.";
    public const string NoteCostAboveTarget = "تكلفة الوجبة في الفترة {0} ج.م، أعلى من المستهدف {1} ج.م بنسبة {2}%.";
    public const string NoteCostUp = "تكلفة الوجبة ارتفعت {0}% عن الفترة السابقة.";
    public const string NoteMealsExpiring = "{0} وجبة تنتهي صلاحيتها خلال {1}.";
    public const string NoteOverEstimate = "{0} بند تجاوزت تكلفة الوجبة فيه التكلفة المقدّرة.";

    /// <summary>«ساعة واحدة»، «ساعتين»، «6 ساعات»، «24 ساعة»: after «خلال».</summary>
    public static string Hours(int hours) => hours == 1 ? "ساعة واحدة" : ArabicCount.Of(hours, "ساعة", "ساعتين", "ساعات", "ساعة");

    /// <summary>«يوم واحد»، «يومين»، «3 أيام»، «30 يومًا»: after «أكثر من».</summary>
    public static string Days(int days) => days == 1 ? "يوم واحد" : ArabicCount.Of(days, "يوم", "يومين", "أيام", "يومًا");

    public static string PurchaseStatus(string status) => status switch
    {
        "Draft" => "بانتظار التأكيد",
        "InProgress" => "قيد التنفيذ",
        "PartiallyReceived" => "مستلم جزئيًا",
        _ => status,
    };

    /// <summary>REVIEW-2026-12 (H2): why a purchase quantity was never put on an order (twin of web <c>kitchenNotOrderedReason</c>).</summary>
    public static string NotOrdered(string? reason) => reason switch
    {
        "ItemInactive" => "تعذّر الشراء: الصنف غير موجود أو غير نشط",
        "OrderNotDraft" => "تعذّر الشراء: أمر الشراء لم يعد مسودة",
        _ => "تعذّر الشراء",
    };

    public static string CostPart(string part) => part switch
    {
        "Recipe" => "مواد الوصفة",
        "Extras" => "مواد إضافية",
        "Labour" => "عمالة",
        "Gas" => "غاز",
        _ => "تكاليف أخرى",
    };
}
