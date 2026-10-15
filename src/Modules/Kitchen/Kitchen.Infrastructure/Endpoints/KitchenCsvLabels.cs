using System.Collections.Frozen;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>
/// CSV-1. The one Arabic label table for the enum values the R1 CSV writes (<see cref="ProductionReportCsv"/>): document
/// statuses (Kitchen's and the Inventory purchase order / receipt ones R1 lists), the cost estimate source, the timeline
/// kind, the material request purpose and the document kind. R1's contract carries names (JSON keeps them); an unknown or
/// empty name passes through unchanged. Twin of association_web <c>src/app/util/enum-labels.ts</c> and
/// <c>src/app/ui/status-flow/status-flow.ts</c> (the words are copied from them verbatim, as the R1 page shows them) and of
/// Finance's <c>FinanceEnumLabels</c> - an Arabic label change updates both repos. The system-written notes and the
/// <c>(none)</c> batch are not enum values: <see cref="KitchenSystemNotes"/> (API-POLISH), applied by the R1 builder.
/// </summary>
internal static class KitchenCsvLabels
{
    /// <summary>association_web <c>ui/status-flow/status-flow.ts</c> <c>STATUS_MAP</c> (the labels): every document status R1 lists.</summary>
    private static readonly FrozenDictionary<string, string> Statuses = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Draft"] = "مسودة",
        ["Confirmed"] = "مؤكد",
        ["Cancelled"] = "ملغي",
        ["Dispatched"] = "مُرسل",
        ["Received"] = "مستلم",
        ["Pending"] = "بانتظار الاستلام",
        ["Submitted"] = "مُرسل للمخزن",
        ["PartiallyIssued"] = "صُرف جزئيًا",
        ["Issued"] = "صُرف بالكامل",
        ["Rejected"] = "مرفوض",
        ["Closed"] = "مغلق",
        ["Produced"] = "تم الإنتاج",
        ["Approved"] = "معتمدة",
        ["Active"] = "نشط",
        ["Paused"] = "موقوف مؤقتًا",
        ["Completed"] = "مكتمل",
        ["AwaitingMaterials"] = "بانتظار المواد",
        ["Ready"] = "جاهز للإنتاج",
        ["MaterialsRejected"] = "المواد مرفوضة",
        ["AwaitingPurchase"] = "بانتظار الشراء",
        ["Sent"] = "أُرسل للمورد",
        ["PartiallyReceived"] = "استُلم جزئيًا",
        ["ClosedShort"] = "أُغلق بالمستلم",
        ["Planned"] = "مخطط",
        ["PendingApproval"] = "بانتظار الاعتماد",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary><c>costEstimateSource</c>.</summary>
    private static readonly FrozenDictionary<string, string> EstimateSources = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Catalogue"] = "كتالوج المورد",
        ["LastReceipt"] = "آخر استلام",
        ["None"] = "بلا سعر",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary><c>productionTimelineKind</c>.</summary>
    private static readonly FrozenDictionary<string, string> TimelineKinds = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Status"] = "تغيير الحالة",
        ["RequestSubmitted"] = "طلب مواد",
        ["DeliveryIssued"] = "صرف من المخزن",
        ["DeliveryReceived"] = "استلام في المطبخ",
        ["PurchaseSent"] = "إرسال أمر الشراء",
        ["PurchaseReceived"] = "استلام أمر الشراء",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary><c>materialRequestPurpose</c>.</summary>
    private static readonly FrozenDictionary<string, string> Purposes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Manual"] = "يدوي",
        ["Initial"] = "أولي",
        ["TopUp"] = "استكمال",
        ["ReRequest"] = "إعادة طلب",
        ["Extra"] = "إضافي",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary><c>productionDocumentKind</c>.</summary>
    private static readonly FrozenDictionary<string, string> DocumentKinds = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["MaterialRequest"] = "طلب مواد",
        ["KitchenDelivery"] = "استلام من المخزن",
        ["PurchaseOrder"] = "أمر شراء",
        ["StockReceipt"] = "استلام في المخزن",
        ["MealBatch"] = "وجبات جاهزة",
        ["MealDistribution"] = "صرف وجبات",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>KX: <c>extraKind</c>. The KX labels below are set here first; KX-W copies them into the web registry.</summary>
    private static readonly FrozenDictionary<string, string> ExtraKinds = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["OutsideRecipe"] = "خارج الوصفة",
        ["RecipeIncrease"] = "زيادة على الوصفة",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>KX: <c>extraReason</c>.</summary>
    private static readonly FrozenDictionary<string, string> ExtraReasons = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SponsorTaste"] = "ذوق الراعي",
        ["MoreBeneficiaries"] = "زيادة المستفيدين",
        ["RecipeShortfall"] = "نقص في الوصفة",
        ["Packaging"] = "تغليف",
        ["Other"] = "أخرى",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>KX: <c>extraCharge</c>.</summary>
    private static readonly FrozenDictionary<string, string> ExtraCharges = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Production"] = "على تكلفة الوجبة",
        ["KitchenOverhead"] = "مصروفات المطبخ العامة",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>KX: <c>extraSourceStatus</c> (C5/C7).</summary>
    private static readonly FrozenDictionary<string, string> ExtraSourceStatuses = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["PurchaseCancelled"] = "أُلغي الشراء",
        ["ClosedShort"] = "أُغلق الشراء ناقصًا",
        ["ReceivedAfterClose"] = "مستلم بعد الإغلاق",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static string? Status(string? name) => Label(Statuses, name);

    public static string? ExtraKind(string? name) => Label(ExtraKinds, name);

    public static string? ExtraReason(string? name) => Label(ExtraReasons, name);

    public static string? ExtraCharge(string? name) => Label(ExtraCharges, name);

    public static string? ExtraSourceStatus(string? name) => Label(ExtraSourceStatuses, name);

    public static string? EstimateSource(string? name) => Label(EstimateSources, name);

    public static string? TimelineKind(string? name) => Label(TimelineKinds, name);

    public static string? Purpose(string? name) => Label(Purposes, name);

    /// <summary><c>MaterialRequest:TopUp</c> → «طلب مواد (استكمال)», like the web's <c>documentKindLabel</c>; the other kinds
    /// map one to one.</summary>
    public static string? DocumentKind(string? kind)
    {
        if (kind is null)
        {
            return null;
        }

        int colon = kind.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? Label(DocumentKinds, kind) : $"{Label(DocumentKinds, kind[..colon])} ({Purpose(kind[(colon + 1)..])})";
    }

    /// <summary>A timeline event's from/to cell: a status, except a submitted request's "to", which is its purpose.</summary>
    public static string? TimelineStatus(string kind, string? name) => kind == "RequestSubmitted" ? Purpose(name) : Status(name);

    private static string? Label(FrozenDictionary<string, string> labels, string? name) =>
        name is not null && labels.TryGetValue(name, out string? label) ? label : name;
}
