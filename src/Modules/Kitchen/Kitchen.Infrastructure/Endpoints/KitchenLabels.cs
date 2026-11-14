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

    public static string Line(string status) => LineStatus.GetValueOrDefault(status, status);

    public static string Plan(string status) => PlanStatus.GetValueOrDefault(status, status);
}
