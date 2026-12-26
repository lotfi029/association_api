using System.Text;
using BuildingBlocks.Web.Csv;
using Kitchen.Contracts.Reports;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>FIX-K4: one CSV column - its Arabic header and its cell (through <see cref="CsvFormat.Cell"/>).</summary>
internal sealed record KitchenCsvColumn<T>(string Header, Func<T, object?> Cell);

/// <summary>
/// FIX-K4: the CSV of every kitchen ROW report (<c>?format=csv</c>). The headers are the report screen's own column labels
/// (web <c>features/kitchen/reports/report-registry.ts</c>), every enum value through the Arabic tables below - twins of web
/// <c>util/enum-labels.ts</c> (<c>kitchenTransferStatus</c>, <c>kitchenDocumentStatus</c>,
/// <c>mealWasteReason</c>, <c>materialWriteOffReason</c>, <c>extra*</c>) and of <see cref="KitchenLabels"/> (lines): an Arabic label change updates both repos (CSV-1). Ids are never a column.
/// </summary>
internal static class KitchenReportCsv
{
    public static readonly Dictionary<string, string> TransferStatus = new()
    {
        ["Draft"] = "مسودة",
        ["Submitted"] = "مُستلم",
        ["InTransit"] = "في الطريق",
        ["Cancelled"] = "ملغى",
    };

    public static readonly Dictionary<string, string> DocumentStatus = new() { ["Draft"] = "مسودة", ["Confirmed"] = "مؤكد", ["Cancelled"] = "ملغى" };

    public static readonly Dictionary<string, string> WasteReason = new()
    {
        ["Expired"] = "منتهي الصلاحية",
        ["Spoiled"] = "فاسد",
        ["Leftover"] = "فائض غير مستهلك",
        ["Other"] = "غير ذلك",
    };

    public static readonly Dictionary<string, string> WriteOffReason = new()
    {
        ["Expired"] = "منتهي الصلاحية",
        ["Spoiled"] = "فاسد",
        ["Damaged"] = "تالف",
        ["Other"] = "غير ذلك",
    };

    public static readonly Dictionary<string, string> ExtraKind = new() { ["OutsideRecipe"] = "خارج الوصفة", ["RecipeIncrease"] = "زيادة على الوصفة" };

    public static readonly Dictionary<string, string> ExtraReason = new()
    {
        ["SponsorTaste"] = "ذوق الكفيل",
        ["MoreBeneficiaries"] = "زيادة المستفيدين",
        ["RecipeShortfall"] = "نقص في الوصفة",
        ["Packaging"] = "تغليف",
        ["Other"] = "أخرى",
    };

    public static readonly Dictionary<string, string> ExtraCharge = new() { ["Production"] = "على تكلفة الوجبة", ["KitchenOverhead"] = "مصروفات المطبخ العامة" };

    public static readonly Dictionary<string, string> ExtraStatus = new()
    {
        // Plan A1: extras need no approval - an extra is on its line (Approved) or removed (Cancelled). Twin of web enum-labels.
        ["Approved"] = "مضافة",
        ["Cancelled"] = "ملغاة",
    };

    public static string? Ar(Dictionary<string, string> table, string? value) => value is null ? null : table.GetValueOrDefault(value, value);

    /// <summary>The word of an enum value, as the column shows it: what the report sorts by.</summary>
    public static Func<TEnum, string> Word<TEnum>(Dictionary<string, string> table)
        where TEnum : struct, Enum => value => table.GetValueOrDefault(value.ToString(), value.ToString());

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
        new("الرقم", r => r.Number), new("التاريخ", r => r.Date), new("الوجبة", r => r.MealNameAr), new("الدفعة", r => r.BatchNumber),
        new("البند", r => r.LineNumber), new("الحصص", r => r.Quantity), new("السبب", r => Ar(WasteReason, r.Reason)), new("القيمة", r => r.Value),
        new("ملاحظات", r => r.Notes),
    ];

    public static readonly KitchenCsvColumn<WriteOffReportRow>[] WriteOffs =
    [
        new("الرقم", r => r.Number), new("التاريخ", r => r.Date), new("البند", r => r.LineNumber),
        new("السبب", r => Ar(WriteOffReason, r.Reason)), new("الحالة", r => Ar(DocumentStatus, r.Status)), new("الصنف", r => r.ItemNameAr), new("الكمية", r => r.Qty),
        new("القيمة", r => r.Value), new("مستند المخزن", r => r.DocumentNumber),
    ];

    public static readonly KitchenCsvColumn<ReturnReportRow>[] Returns =
    [
        new("الرقم", r => r.Number), new("التاريخ", r => r.Date), new("البند", r => r.LineNumber),
        new("الحالة", r => Ar(DocumentStatus, r.Status)), new("الصنف", r => r.ItemNameAr), new("الكمية", r => r.Qty), new("القيمة", r => r.Value),
        new("السبب", r => r.Reason), new("مستند التحويل", r => r.DocumentNumber),
    ];

    public static readonly KitchenCsvColumn<StoreStockReportRow>[] StoreStock =
    [
        new("المخزن", r => r.StoreNameAr), new("الصنف", r => r.ItemNameAr), new("الرصيد", r => r.Qty),
        new("المحتجز للبنود", r => r.Attributed), new("المشترك", r => r.Shared), new("السعر", r => r.Rate), new("القيمة", r => r.Value),
    ];

    public static readonly KitchenCsvColumn<ExtraReportRow>[] Extras =
    [
        new("الرقم", r => r.Number), new("التاريخ", r => r.Date), new("البند", r => r.LineNumber), new("الوجبة", r => r.MealNameAr),
        new("الصنف", r => r.ItemNameAr), new("النوع", r => Ar(ExtraKind, r.Kind)), new("الكمية", r => r.Quantity), new("السبب", r => Ar(ExtraReason, r.Reason)),
        new("التحميل", r => Ar(ExtraCharge, r.Charge)), new("الحالة", r => Ar(ExtraStatus, r.Status)), new("القيمة التقديرية", r => r.EstimatedValue),
    ];
}
