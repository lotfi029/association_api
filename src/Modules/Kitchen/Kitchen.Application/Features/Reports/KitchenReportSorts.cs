using BuildingBlocks.Pagination;
using Kitchen.Contracts.Reports;
using Kitchen.Infrastructure.Endpoints;

namespace Kitchen.Application.Features.Reports;

/// <summary>What each column title of the kitchen reports sorts by: the value the web's registry shows under that key. The five
/// reports of <c>KitchenReports.cs</c> and the store stock hold every row, already without the money the caller may not see, so a
/// money key finds no value and leaves the report's own order. The other four page in SQL, where the stored money would give its
/// order away: they ask <see cref="Of"/> first.</summary>
internal static class KitchenReportSorts
{
    /// <summary>The money key of the four reports that page in SQL.</summary>
    public const string Value = "value";

    /// <summary>The item's name is Inventory's: these keys sort in memory.</summary>
    public const string Item = "item";

    public static readonly SortColumns<ProductionCostRow> ProductionCost = new()
    {
        ["meal"] = r => r.MealNameAr,
        ["status"] = r => KitchenLabels.Line(r.Status),
        ["date"] = r => r.PlannedDate,
        ["servings"] = r => (r.ProducedServings, r.PlannedServings), // «منتج / مخطط»
        ["est"] = r => r.EstCost,
        ["actual"] = r => r.ActualCost,
        ["per"] = r => r.ActualPerServing,
        ["estPer"] = r => r.EstPerServing,
        ["waste"] = r => r.WasteCost,
        ["extras"] = r => r.ExtrasCost,
        ["overhead"] = r => r.OverheadExtras,
        ["variance"] = r => r.Variance,
    };

    public static readonly SortColumns<MaterialsReconciliationRow> Materials = new()
    {
        ["meal"] = r => r.MealNameAr,
        [Item] = r => r.ItemNameAr,
        ["planned"] = r => r.Planned,
        ["received"] = r => r.Received,
        ["shared"] = r => r.FromShared,
        ["returned"] = r => r.Returned,
        ["net"] = r => r.NetIssued,
        ["consumed"] = r => r.Consumed,
        ["wasted"] = r => r.Wasted,
        ["released"] = r => r.Released,
        ["retained"] = r => r.Retained,
    };

    public static readonly SortColumns<ProductionTimeRow> ProductionTime = new()
    {
        ["meal"] = r => r.MealNameAr,
        ["status"] = r => KitchenLabels.Line(r.Status),
        ["planned"] = r => r.PlannedDate,
        ["ready"] = r => r.EstReadyDate,
        ["first"] = r => r.FirstRunAtUtc,
        ["last"] = r => r.LastRunAtUtc,
        ["runs"] = r => r.RunCount,
        ["hours"] = r => r.Hours,
        ["produced"] = r => r.ProducedServings,
        ["perHour"] = r => r.ServingsPerHour,
        ["delay"] = r => r.DelayDays,
    };

    public static readonly SortColumns<CostPerServingRow> CostPerServing = new()
    {
        ["meal"] = r => r.MealNameAr,
        ["lines"] = r => r.Lines,
        ["servings"] = r => r.Servings,
        ["min"] = r => r.Min,
        ["avg"] = r => r.Average,
        ["max"] = r => r.Max,
        ["est"] = r => r.Estimate,
        ["variance"] = r => r.Variance,
    };

    public static readonly SortColumns<TransferReportRow> Transfers = new()
    {
        [Item] = r => r.ItemNameAr,
        ["status"] = r => KitchenReportCsv.Ar(KitchenReportCsv.TransferStatus, r.Status),
        ["line"] = r => r.LineNumber,
        ["sent"] = r => r.Sent,
        ["received"] = r => r.Received,
        ["loss"] = r => r.TransitLoss,
        ["lossValue"] = r => r.TransitLossValue,
        ["reason"] = r => r.ShortfallReason,
        ["at"] = r => r.ReceivedAtUtc,
    };

    public static readonly SortColumns<StoreStockReportRow> StoreStock = new()
    {
        [Item] = r => r.ItemNameAr,
        ["store"] = r => r.StoreNameAr,
        ["qty"] = r => r.Qty,
        ["attributed"] = r => r.Attributed,
        ["shared"] = r => r.Shared,
        ["rate"] = r => r.Rate,
        [Value] = r => r.Value,
    };

    public static readonly string[] MealWaste = ["meal", "date", "batch", "line", "qty", "reason", Value];
    public static readonly string[] WriteOffs = [Item, "date", "line", "reason", "status", "qty", Value];
    public static readonly string[] Returns = [Item, "date", "line", "status", "qty", Value, "doc"];
    public static readonly string[] Extras = [Item, "date", "line", "meal", "kind", "qty", "reason", "charge", "status", Value];

    /// <summary>The sort of a report that pages in SQL; none for the money key when the caller does not see money.</summary>
    public static ReportSort? Of(string? sort, bool money) => ReportSort.Parse(sort) is { } by && (money || by.Key != Value) ? by : null;
}
