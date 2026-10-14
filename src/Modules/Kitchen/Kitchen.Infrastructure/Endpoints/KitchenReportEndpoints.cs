using System.Globalization;
using System.Text;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>SE-A3: R1 (production cost report, per order and per plan, with a CSV export per section - F8) and R2
/// (season sponsor report and one sponsor's letter) under <c>/api/kitchen/reports</c>, the plan's paths.</summary>
internal sealed class KitchenReportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder reports = app.MapGroup("/api/kitchen/reports").WithTags("Kitchen.Reports");

        reports.MapGet("/production/{orderId:guid}", async (
            Guid orderId, IQueryHandler<GetProductionReportQuery, ProductionReport> handler, CancellationToken ct) =>
        {
            Result<ProductionReport> result = await handler.HandleAsync(new GetProductionReportQuery(orderId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        // F8: one section as UTF-8 CSV (with BOM, so a spreadsheet opens the Arabic correctly).
        reports.MapGet("/production/{orderId:guid}/csv", async (
            Guid orderId, string section, IQueryHandler<GetProductionReportQuery, ProductionReport> handler, CancellationToken ct) =>
        {
            Result<ProductionReport> result = await handler.HandleAsync(new GetProductionReportQuery(orderId), ct);
            if (result.IsFailure)
            {
                return result.ToProblem();
            }

            string? csv = ProductionReportCsv.Render(result.Value!, section);
            return csv is null
                ? Result.Failure(ReportErrors.UnknownSection).ToProblem()
                : Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8",
                    $"{result.Value!.Header.OrderNumber}-{section}.csv");
        }).RequirePermission(KitchenPermissions.Reports.Export);

        reports.MapGet("/production-plan/{planId:guid}", async (
            Guid planId, IQueryHandler<GetProductionPlanReportQuery, ProductionPlanReport> handler, CancellationToken ct) =>
        {
            Result<ProductionPlanReport> result = await handler.HandleAsync(new GetProductionPlanReportQuery(planId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/season/{seasonId:guid}", async (
            Guid seasonId, IQueryHandler<GetSeasonReportQuery, SeasonReport> handler, CancellationToken ct, bool live = false) =>
        {
            Result<SeasonReport> result = await handler.HandleAsync(new GetSeasonReportQuery(seasonId, live), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/season/{seasonId:guid}/sponsor/{supplierId:guid}", async (
            Guid seasonId, Guid supplierId, IQueryHandler<GetSeasonSponsorReportQuery, SeasonSponsorReport> handler, CancellationToken ct,
            bool live = false) =>
        {
            Result<SeasonSponsorReport> result = await handler.HandleAsync(new GetSeasonSponsorReportQuery(seasonId, supplierId, live), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);
    }
}

/// <summary>SE-A3 (F8): R1 sections as CSV - quantities, ingredients, cost (FIX-5: plus the meal-cost lines), money, timeline,
/// people, documents.
/// Arabic column headings; invariant numbers. CSV-1: every enum value through <see cref="KitchenCsvLabels"/>; the timeline
/// time is the UTC stamp written as local <c>yyyy-MM-dd HH:mm</c> by <see cref="CsvFormat"/> (was ISO UTC, «الوقت (UTC)»).
/// FIX-2 (B5): a text cell starting with = + - @ tab or CR gets a leading apostrophe (no spreadsheet formula injection
/// from a name); numbers are left alone. FIX-2 (D2): the report is already
/// redacted for the caller, so money cells are empty without <c>Kitchen.Costing.View</c>.</summary>
internal static class ProductionReportCsv
{
    public static string? Render(ProductionReport report, string section)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendLine(string.Join(',', cells.Select(Cell)));
        switch (section.ToLowerInvariant())
        {
            case "quantities":
                Row("المطلوب", "دفعات", "المُنتَج", "الموزّع", "الهالك", "المتبقي", "الراعي");
                ProductionReportQuantities q = report.Quantities;
                Row(q.ServingsRequested, q.Batches, q.ServingsProduced, q.Distributed, q.Wasted, q.Remaining, report.Header.SponsorNameAr);
                break;
            case "ingredients":
                Row("الصنف", "الوحدة", "للوصفة", "المخطط", "الفعلي", "الفرق", "الفرق %", "التشغيلات");
                foreach (ProductionReportIngredient i in report.Ingredients)
                {
                    Row(i.ProductNameAr, i.UnitNameAr, i.RecipeQtyPerYield, i.Planned, i.Actual, i.Variance, i.VariancePercent,
                        string.Join(" | ", i.Batches.Select(b => $"{b.BatchNumber} {b.SupplierNameAr} {b.Quantity.ToString(CultureInfo.InvariantCulture)}")));
                }

                break;
            case "cost":
                Row("الصنف", "كمية مُقيّمة", "تكلفة فعلية", "كمية غير مُقيّمة", "سعر تقديري", "مصدر التقدير", "قيمة تقديرية");
                foreach (ProductionReportCostLine c in report.Cost.Lines)
                {
                    Row(c.ProductNameAr, c.ValuedQty, c.ValuedCost, c.UnvaluedQty, c.EstimatedUnitCost, KitchenCsvLabels.EstimateSource(c.EstimateSource), c.EstimatedValue);
                }

                Row("الإجمالي", null, report.Cost.ValuedCost, report.Cost.UnvaluedQty, null, null, report.Cost.EstimatedUnvaluedValue);
                Row("التكلفة الكاملة التقديرية", null, report.Cost.EstimatedFullCost, null, null, null, null);

                // FIX-5: the cost of one meal in the batch - the same lines as /meal-cost (null without Costing.View).
                if (report.MealCost is { } mc)
                {
                    Row();
                    Row("تكلفة الوجبة", mc.Basis == "Produced" ? "المنتج فعلاً" : "المخطط", "عدد الوجبات", mc.Servings);
                    Row("الصنف", "الوحدة", "كمية الدفعة", "كمية الوجبة", "سعر الوحدة", "المصدر", "تكلفة الدفعة", "تكلفة الوجبة");
                    foreach (Kitchen.Contracts.Costing.MealCostLine l in mc.Lines)
                    {
                        Row(l.ProductNameAr, l.UnitNameAr, l.BatchQuantity, l.QuantityPerMeal, l.UnitValue, SourceAr(l.ValueSource), l.BatchMoney, l.MoneyPerMeal);
                    }

                    Row("تكلفة الدفعة المحسوبة", null, null, null, null, null, mc.ComputedBatchMoney, mc.ComputedMoneyPerMeal);
                    Row("تكلفة الدفعة المعتمدة", mc.Override is null ? null : "معدّلة يدوياً", null, null, null, mc.Override?.Note, mc.BatchMoney, mc.MoneyPerMeal);
                }

                break;
            case "money":
                Row("أمر الشراء", "الصنف", "الكمية", "المستلم", "سعر تقديري", "قيمة تقديرية", "سعر فعلي", "قيمة فعلية", "الفرق");
                foreach (ProductionReportMoneyLine m in report.Money.Lines)
                {
                    Row(m.PurchaseOrderNumber, m.ProductNameAr, m.Quantity, m.Received, m.EstimatedUnitCost, m.EstimatedValue, m.ActualUnitValue, m.ActualValue, m.Difference);
                }

                break;
            case "timeline":
                Row("الوقت", "النوع", "المرجع", "من", "إلى", "الموظف", "ملاحظة");
                foreach (ProductionTimelineEvent e in report.Time.Events)
                {
                    Row(e.AtUtc, KitchenCsvLabels.TimelineKind(e.Kind), e.Reference, KitchenCsvLabels.TimelineStatus(e.Kind, e.FromStatus),
                        KitchenCsvLabels.TimelineStatus(e.Kind, e.ToStatus), e.EmployeeNameAr, e.Note);
                }

                break;
            case "people":
                Row("الدور", "الاسم");
                Row("أطلق", report.People.ReleasedBy?.NameAr);
                foreach (PersonRef p in report.People.ReceivedBy)
                {
                    Row("استلم", p.NameAr);
                }

                Row("أنتج", report.People.ProducedBy?.NameAr);
                foreach (PersonRef p in report.People.SeasonStaff)
                {
                    Row("طاقم الموسم", p.NameAr);
                }

                break;
            case "documents":
                Row("النوع", "الرقم", "الحالة");
                ProductionReportDocuments d = report.Documents;
                foreach (DocumentRef doc in d.Requests.Concat(d.Deliveries).Concat(d.PurchaseOrders).Concat(d.Receipts).Concat(d.Distributions))
                {
                    Row(KitchenCsvLabels.DocumentKind(doc.Kind), doc.Number, KitchenCsvLabels.Status(doc.Status));
                }

                if (d.MealBatch is { } batch)
                {
                    Row(KitchenCsvLabels.DocumentKind(batch.Kind), batch.Number, null);
                }

                break;
            case "extras":
                // KX (FR-017.15): every extra on the order; the value is already redacted without Kitchen.Costing.View.
                Row("الرقم", "الصنف", "الوحدة", "النوع", "الكمية", "السبب", "التفاصيل", "التحميل", "من المطبخ", "من المخزن", "للشراء",
                    "قيمة تقديرية", "الحالة", "حالة المصدر", "أمر الشراء");
                foreach (ProductionReportExtra x in report.Extras ?? [])
                {
                    Row(x.Number, x.ProductNameAr, x.UnitNameAr, KitchenCsvLabels.ExtraKind(x.Kind), x.Quantity, KitchenCsvLabels.ExtraReason(x.Reason),
                        x.ReasonText, KitchenCsvLabels.ExtraCharge(x.Charge), x.FromKitchenQty, x.FromStoreQty, x.ToPurchaseQty, x.EstimatedValue,
                        KitchenCsvLabels.Status(x.Status), KitchenCsvLabels.ExtraSourceStatus(x.SourceStatus), x.PurchaseOrderNumber);
                }

                break;
            default:
                return null;
        }

        return sb.ToString();
    }

    private static string SourceAr(string source) => source switch
    {
        "Actual" => "فعلي",
        "Estimate" => "تقديري",
        _ => "بلا سعر",
    };

    /// <summary>Finance F8 (R12): the cell format and its formula-injection guard now live in
    /// <see cref="CsvFormat.Cell"/>; this CSV was proved byte-identical before and after the move.</summary>
    private static string Cell(object? value) => CsvFormat.Cell(value);
}
