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
}
