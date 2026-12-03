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

    private static readonly Dictionary<string, string> PlanStatus = new()
    {
        ["Draft"] = "مسودة",
        ["Approved"] = "معتمدة",
        ["InProgress"] = "قيد التنفيذ",
        ["Completed"] = "مكتمل",
        ["Closed"] = "مغلق",
        ["Cancelled"] = "ملغاة",
    };

    private static readonly Dictionary<string, string> MissedReasonAr = new()
    {
        ["PeriodEnded"] = "انتهت الفترة",
        ["MaterialsShortage"] = "نقص المواد",
        ["PurchaseDelay"] = "تأخر الشراء",
        ["StaffShortage"] = "نقص العاملين",
        ["KitchenProblem"] = "مشكلة في المطبخ",
        ["FewerBeneficiaries"] = "مستفيدون أقل",
        ["SponsorChange"] = "تغيير من الراعي",
        ["SeasonEnded"] = "انتهى الموسم",
        ["Other"] = "أخرى",
    };

    /// <summary>KW2: the missed reason as server-written history text (twin of web `kitchenMissedReason`).</summary>
    public static string Missed(string reason) => MissedReasonAr.GetValueOrDefault(reason, reason);

    public static string Line(string status) => LineStatus.GetValueOrDefault(status, status);

    public static string Plan(string status) => PlanStatus.GetValueOrDefault(status, status);

    // KH: the kitchen home - the spend parts and the insight / decision sentences. Twins of web `util/enum-labels.ts`
    // (`kitchenSpendKind`) and the home page's copy; a word changed here changes there.
    private static readonly Dictionary<string, string> SpendKind = new()
    {
        ["Materials"] = "مواد خام",
        ["Labour"] = "عمالة",
        ["Gas"] = "غاز",
        ["Other"] = "أخرى",
    };

    public static string Spend(string kind) => SpendKind.GetValueOrDefault(kind, kind);

    public const string InsightFundLow = "رصيد الصندوق يكفي {0} يومًا فقط بمتوسط الصرف الحالي (الحد {1} أيام).";
    public const string InsightFundEmpty = "رصيد صندوق المطبخ {0} ج.م ولا يكفي لأي صرف جديد.";
    public const string InsightExpiring = "{0} دفعة وجبات تنتهي صلاحيتها خلال 24 ساعة ({1} وجبة).";
    public const string InsightCostAbove = "تكلفة الوجبة هذا الأسبوع {0} ج.م، أعلى من المستهدف {1} ج.م بنسبة {2}%.";
    public const string InsightCostBelow = "تكلفة الوجبة هذا الأسبوع {0} ج.م، ضمن المستهدف {1} ج.م.";
    public const string InsightSeasonBehind = "الموسم متأخر: أُنتج {0}% من المخطط بعد مرور {1}% من مدته.";
    public const string InsightSeasonAhead = "الموسم يسبق خطته: أُنتج {0}% من المخطط بعد مرور {1}% من مدته.";
    public const string InsightProductionUp = "إنتاج اليوم أعلى بنسبة {0}% من نفس اليوم الأسبوع الماضي.";
    public const string InsightProductionDown = "إنتاج اليوم أقل بنسبة {0}% من نفس اليوم الأسبوع الماضي.";

    public const string DecisionMealsExpiringTitle = "وجبات تنتهي صلاحيتها قريبًا";
    public const string DecisionMealsExpiringDetail = "{0} وجبة من {1} في الدفعة {2} تنتهي صلاحيتها {3}. توزَّع أم تُسجَّل هالكًا؟";
    public const string DecisionLineMissingTitle = "بند ينقصه مواد";
    public const string DecisionLineMissingDetail = "البند {0} ({1}) مخطط له {2} وما زال بانتظار المواد. هل تنشئ أمر شراء؟";
    public const string DecisionPoFinanceTitle = "أمر شراء بانتظار اعتماد المالية";
    public const string DecisionPoFinanceDetail = "أمر الشراء {0} مسودة منذ {1} يومًا ولم تعتمده المالية بعد.";
    public const string DecisionPoReceiveTitle = "أمر شراء جاهز للاستلام";
    public const string DecisionPoReceiveDetail = "أمر الشراء {0} مُرسل للمورد منذ {1}. هل وصلت البضاعة؟";
    public const string DecisionTransferTitle = "تحويل مواد بانتظار الاستلام";
    public const string DecisionTransferDetail = "طلب المواد {0} له تحويل لم يُستلم في مخزن المطبخ بعد.";
    public const string DecisionExtraTitle = "مادة إضافية تنتظر اعتمادك";
    public const string DecisionExtraDetail = "الطلب {0} على البند {1}: {2}.";
    public const string DecisionFundLowTitle = "رصيد صندوق المطبخ منخفض";
    public const string DecisionFundLowDetail = "الرصيد {0} ج.م يكفي {1} يومًا بمتوسط الصرف الحالي. هل تطلب تمويلًا؟";
    public const string DecisionLineFinishTitle = "بند أُنتج ولم يُنهَ";
    public const string DecisionWithinHours = "خلال {0} ساعة";
    public const string DecisionLineFinishDetail = "البند {0} ({1}) قيد الإنتاج منذ {2}. هل انتهى الإنتاج؟";
}
