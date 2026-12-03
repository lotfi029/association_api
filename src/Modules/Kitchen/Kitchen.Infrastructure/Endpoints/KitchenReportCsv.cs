using System.Text;
using BuildingBlocks.Web.Csv;
using Kitchen.Contracts.Reports;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>FIX-K4: one CSV column - its Arabic header and its cell (through <see cref="CsvFormat.Cell"/>).</summary>
internal sealed record KitchenCsvColumn<T>(string Header, Func<T, object?> Cell);

/// <summary>
/// FIX-K4: the CSV of every kitchen ROW report (<c>?format=csv</c>). The headers are the report screen's own column labels
/// (web <c>features/kitchen/reports/report-registry.ts</c>), every enum value through the Arabic tables below - twins of web
/// <c>util/enum-labels.ts</c> (<c>kitchenRequestStatus</c>, <c>kitchenTransferStatus</c>, <c>kitchenDocumentStatus</c>,
/// <c>mealWasteReason</c>, <c>materialWriteOffReason</c>, <c>extra*</c>) and of <see cref="KitchenLabels"/> (lines, plans, missed
/// reasons): an Arabic label change updates both repos (CSV-1). Ids are never a column.
/// </summary>
internal static class KitchenReportCsv
{
    private static readonly Dictionary<string, string> RequestStatus = new()
    {
        ["Draft"] = "مسودة",
        ["Approved"] = "معتمد",
        ["InProgress"] = "قيد التنفيذ",
        ["Completed"] = "مكتمل",
        ["PartiallyCompleted"] = "مكتمل جزئيًا",
        ["Cancelled"] = "ملغى",
    };

    private static readonly Dictionary<string, string> TransferStatus = new()
    {
        ["Draft"] = "مسودة",
        ["Submitted"] = "مُستلم",
        ["InTransit"] = "في الطريق",
        ["Cancelled"] = "ملغى",
    };

    private static readonly Dictionary<string, string> DocumentStatus = new() { ["Draft"] = "مسودة", ["Confirmed"] = "مؤكد", ["Cancelled"] = "ملغى" };

    private static readonly Dictionary<string, string> WasteReason = new()
    {
        ["Expired"] = "منتهي الصلاحية",
        ["Spoiled"] = "فاسد",
        ["Leftover"] = "فائض غير مستهلك",
        ["Other"] = "غير ذلك",
    };

    private static readonly Dictionary<string, string> WriteOffReason = new()
    {
        ["Expired"] = "منتهي الصلاحية",
        ["Spoiled"] = "فاسد",
        ["Damaged"] = "تالف",
        ["Other"] = "غير ذلك",
    };

    private static readonly Dictionary<string, string> ExtraKind = new() { ["OutsideRecipe"] = "خارج الوصفة", ["RecipeIncrease"] = "زيادة على الوصفة" };

    private static readonly Dictionary<string, string> ExtraReason = new()
    {
        ["SponsorTaste"] = "ذوق الراعي",
        ["MoreBeneficiaries"] = "زيادة المستفيدين",
        ["RecipeShortfall"] = "نقص في الوصفة",
        ["Packaging"] = "تغليف",
        ["Other"] = "أخرى",
    };

    private static readonly Dictionary<string, string> ExtraCharge = new() { ["Production"] = "على تكلفة الوجبة", ["KitchenOverhead"] = "مصروفات المطبخ العامة" };

    private static readonly Dictionary<string, string> ExtraStatus = new()
    {
        ["PendingApproval"] = "بانتظار الاعتماد",
        ["Approved"] = "معتمدة",
        ["Rejected"] = "مرفوض",
        ["Cancelled"] = "ملغي",
    };

    /// <summary>Twins of web <c>report-registry.ts</c> <c>HISTORY_KIND</c> / <c>HISTORY_ACTION</c>.</summary>
    private static readonly Dictionary<string, string> HistoryKind = new() { ["MealPlan"] = "خطة وجبة", ["OperationalPlan"] = "خطة تشغيلية" };

    private static readonly Dictionary<string, string> HistoryAction = new()
    {
        ["Added"] = "أُضيفت الوجبة للخطة",
        ["AutoAdded"] = "أُضيفت تلقائيًا",
        ["TargetChanged"] = "تغيّر المستهدف",
        ["StatusChanged"] = "تغيّرت الحالة",
    };

    private static string? Ar(Dictionary<string, string> table, string? value) => value is null ? null : table.GetValueOrDefault(value, value);

    public static string Write<T>(IReadOnlyList<T> rows, IReadOnlyList<KitchenCsvColumn<T>> columns)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CsvFormat.Row([.. columns.Select(c => (object?)c.Header)]));
        foreach (T row in rows)
        {
            sb.AppendLine(CsvFormat.Row([.. columns.Select(c => c.Cell(row))]));
        }

        return sb.ToString();
    }

    public static readonly KitchenCsvColumn<MissedReportRow>[] Missed =
    [
        new("الخطة", r => $"{r.PlanNameAr} ({r.PlanNumber})"), new("الوجبة", r => r.MealNameAr), new("من", r => r.FromDate), new("إلى", r => r.ToDate),
        new("انتهت في", r => r.EndedOn), new("المخطط", r => r.Planned), new("المنفذ", r => r.Actual), new("الفائت", r => r.Missed),
        new("السبب", r => r.ReasonText is { Length: > 0 } t ? $"{KitchenLabels.Missed(r.Reason)}: {t}" : KitchenLabels.Missed(r.Reason)),
    ];

    public static readonly KitchenCsvColumn<PlanningHistoryRow>[] PlanningHistory =
    [
        new("الوقت", r => r.AtUtc), new("النوع", r => Ar(HistoryKind, r.Kind)), new("الرقم", r => r.Number), new("الوجبة", r => r.MealNameAr),
        new("الإجراء", r => Ar(HistoryAction, r.Action)), new("من الحالة", r => r.FromStatus is null ? null : KitchenLabels.Plan(r.FromStatus)),
        new("إلى الحالة", r => r.ToStatus is null ? null : KitchenLabels.Plan(r.ToStatus)), new("المستهدف السابق", r => r.OldTarget),
        new("المستهدف الجديد", r => r.NewTarget), new("ملاحظة", r => r.Note),
    ];

    public static readonly KitchenCsvColumn<ProductionCostRow>[] ProductionCost =
    [
        new("البند", r => r.Number), new("الوجبة", r => r.MealNameAr), new("الحالة", r => KitchenLabels.Line(r.Status)), new("التاريخ المخطط", r => r.PlannedDate),
        new("الحصص المخططة", r => r.PlannedServings), new("الحصص المنتجة", r => r.ProducedServings), new("التكلفة التقديرية", r => r.EstCost),
        new("تكلفة المواد", r => r.MaterialsCost), new("تكاليف أخرى", r => r.OtherCost),
        new("التكلفة الفعلية", r => r.ActualCost), new("تكلفة الحصة", r => r.ActualPerServing), new("تقدير الحصة", r => r.EstPerServing),
        new("الهدر", r => r.WasteCost), new("مواد إضافية", r => r.ExtrasCost), new("إضافية على المصاريف", r => r.OverheadExtras), new("فرق الحصة", r => r.Variance),
    ];

    public static readonly KitchenCsvColumn<MaterialsReconciliationRow>[] Materials =
    [
        new("البند", r => r.LineNumber), new("الوجبة", r => r.MealNameAr), new("الصنف", r => r.ItemNameAr), new("المخطط", r => r.Planned),
        new("المستلم", r => r.Received), new("من المشترك", r => r.FromShared), new("المرتجع", r => r.Returned), new("صافي المصروف", r => r.NetIssued),
        new("المستهلك", r => r.Consumed), new("الهدر", r => r.Wasted), new("المحرر", r => r.Released), new("المحتجز", r => r.Retained),
    ];

    public static readonly KitchenCsvColumn<ProductionTimeRow>[] ProductionTime =
    [
        new("البند", r => r.Number), new("الوجبة", r => r.MealNameAr), new("الحالة", r => KitchenLabels.Line(r.Status)), new("التاريخ المخطط", r => r.PlannedDate),
        new("الجاهزية المتوقعة", r => r.EstReadyDate), new("أول تشغيل", r => r.FirstRunAtUtc), new("آخر تشغيل", r => r.LastRunAtUtc),
        new("دفعات التشغيل", r => r.RunCount), new("الساعات", r => r.Hours), new("الحصص المنتجة", r => r.ProducedServings),
        new("حصص في الساعة", r => r.ServingsPerHour), new("التأخير (يوم)", r => r.DelayDays),
    ];

    public static readonly KitchenCsvColumn<RequestReportRow>[] Requests =
    [
        new("الطلب", r => r.Number), new("تاريخ الطلب", r => r.RequestedOn), new("الحالة", r => Ar(RequestStatus, r.Status)), new("البنود", r => r.Lines.Count),
        new("المخطط", r => r.PlannedServings), new("المنتج", r => r.ProducedServings), new("زيادة / نقص", r => r.OverUnder),
        new("التكلفة الفعلية", r => r.ActualCost), new("تكلفة الحصة", r => r.ActualPerServing), new("الهدر", r => r.WasteCost),
    ];

    public static readonly KitchenCsvColumn<CostPerServingRow>[] CostPerServing =
    [
        new("الوجبة", r => r.MealNameAr), new("البنود", r => r.Lines), new("الحصص", r => r.Servings), new("الأدنى", r => r.Min), new("المتوسط", r => r.Average),
        new("الأعلى", r => r.Max), new("تقدير الوصفة", r => r.Estimate), new("الفرق", r => r.Variance),
    ];

    public static readonly KitchenCsvColumn<TransferReportRow>[] Transfers =
    [
        new("التحويل", r => r.Number), new("الحالة", r => Ar(TransferStatus, r.Status)), new("البند", r => r.LineNumber), new("الصنف", r => r.ItemNameAr),
        new("المرسل", r => r.Sent), new("المستلم", r => r.Received), new("فاقد النقل", r => r.TransitLoss), new("قيمة الفاقد", r => r.TransitLossValue),
        new("سبب النقص", r => r.ShortfallReason), new("وقت الاستلام", r => r.ReceivedAtUtc),
    ];

    public static readonly KitchenCsvColumn<MealWasteReportRow>[] MealWaste =
    [
        new("الرقم", r => r.Number), new("المطبخ", r => r.KitchenNameAr), new("التاريخ", r => r.Date), new("الوجبة", r => r.MealNameAr), new("الدفعة", r => r.BatchNumber),
        new("البند", r => r.LineNumber), new("الحصص", r => r.Quantity), new("السبب", r => Ar(WasteReason, r.Reason)), new("القيمة", r => r.Value),
        new("ملاحظات", r => r.Notes),
    ];

    public static readonly KitchenCsvColumn<WriteOffReportRow>[] WriteOffs =
    [
        new("الرقم", r => r.Number), new("المطبخ", r => r.KitchenNameAr), new("التاريخ", r => r.Date), new("البند", r => r.LineNumber),
        new("السبب", r => Ar(WriteOffReason, r.Reason)), new("الحالة", r => Ar(DocumentStatus, r.Status)), new("الصنف", r => r.ItemNameAr), new("الكمية", r => r.Qty),
        new("القيمة", r => r.Value), new("مستند المخزن", r => r.DocumentNumber),
    ];

    public static readonly KitchenCsvColumn<ReturnReportRow>[] Returns =
    [
        new("الرقم", r => r.Number), new("المطبخ", r => r.KitchenNameAr), new("التاريخ", r => r.Date), new("البند", r => r.LineNumber),
        new("الحالة", r => Ar(DocumentStatus, r.Status)), new("الصنف", r => r.ItemNameAr), new("الكمية", r => r.Qty), new("القيمة", r => r.Value),
        new("السبب", r => r.Reason), new("مستند التحويل", r => r.DocumentNumber),
    ];

    public static readonly KitchenCsvColumn<StoreStockReportRow>[] StoreStock =
    [
        new("المطبخ", r => r.KitchenNameAr), new("المخزن", r => r.StoreNameAr), new("الصنف", r => r.ItemNameAr), new("الرصيد", r => r.Qty),
        new("المحتجز للبنود", r => r.Attributed), new("المشترك", r => r.Shared), new("السعر", r => r.Rate), new("القيمة", r => r.Value),
    ];

    public static readonly KitchenCsvColumn<ExtraReportRow>[] Extras =
    [
        new("الرقم", r => r.Number), new("المطبخ", r => r.KitchenNameAr), new("التاريخ", r => r.Date), new("البند", r => r.LineNumber), new("الوجبة", r => r.MealNameAr),
        new("الصنف", r => r.ItemNameAr), new("النوع", r => Ar(ExtraKind, r.Kind)), new("الكمية", r => r.Quantity), new("السبب", r => Ar(ExtraReason, r.Reason)),
        new("التحميل", r => Ar(ExtraCharge, r.Charge)), new("الحالة", r => Ar(ExtraStatus, r.Status)), new("القيمة التقديرية", r => r.EstimatedValue),
    ];
}
