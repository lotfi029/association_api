using BuildingBlocks;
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

/// <summary>K10. Every report is gated by <c>Kitchen.Reports.View</c>; a caller passing
/// <c>export=true</c> additionally needs <c>Kitchen.Reports.Export</c> (mirroring Inventory's own
/// INV-FIX-5/H6 shape exactly - the check runs before the query even reaches its handler).
/// Default paging: <c>Page</c> zero-based, <c>PageSize</c> 50, capped at 200 normally and 5000
/// when exporting.</summary>
internal sealed class ReportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder reports = app.MapGroup("/api/kitchen-reports").WithTags("Kitchen.Reports");

        reports.MapGet("/stock", async (
            IQueryHandler<GetKitchenStockReportQuery, KitchenStockReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, Guid? productId = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<KitchenStockReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<KitchenStockReportPage> result = await handler.HandleAsync(new GetKitchenStockReportQuery(kitchenId, productId, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/consumption", async (
            IQueryHandler<GetConsumptionReportQuery, ConsumptionReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, Guid? productId = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<ConsumptionReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<ConsumptionReportPage> result = await handler.HandleAsync(new GetConsumptionReportQuery(kitchenId, productId, fromDate, toDate, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/production-cost", async (
            IQueryHandler<GetProductionCostReportQuery, ProductionCostReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, Guid? mealId = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<ProductionCostReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<ProductionCostReportPage> result = await handler.HandleAsync(new GetProductionCostReportQuery(kitchenId, mealId, fromDate, toDate, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/meal-distributions", async (
            IQueryHandler<GetMealDistributionReportQuery, MealDistributionReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, string? mode = null, Guid? beneficiaryId = null, DateOnly? fromDate = null, DateOnly? toDate = null,
            int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<MealDistributionReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<MealDistributionReportPage> result = await handler.HandleAsync(
                new GetMealDistributionReportQuery(kitchenId, mode, beneficiaryId, fromDate, toDate, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/material-waste", async (
            IQueryHandler<GetMaterialWasteReportQuery, MaterialWasteReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<MaterialWasteReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<MaterialWasteReportPage> result = await handler.HandleAsync(new GetMaterialWasteReportQuery(kitchenId, fromDate, toDate, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/meal-waste", async (
            IQueryHandler<GetMealWasteReportQuery, MealWasteReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<MealWasteReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<MealWasteReportPage> result = await handler.HandleAsync(new GetMealWasteReportQuery(kitchenId, fromDate, toDate, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/request-fulfilment", async (
            IQueryHandler<GetRequestFulfilmentReportQuery, RequestFulfilmentReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<RequestFulfilmentReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<RequestFulfilmentReportPage> result = await handler.HandleAsync(new GetRequestFulfilmentReportQuery(kitchenId, fromDate, toDate, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/planned-vs-produced", async (
            IQueryHandler<GetPlannedVsProducedReportQuery, PlannedVsProducedReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<PlannedVsProducedReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<PlannedVsProducedReportPage> result = await handler.HandleAsync(new GetPlannedVsProducedReportQuery(kitchenId, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        reports.MapGet("/material-returns", async (
            IQueryHandler<GetMaterialReturnReportQuery, MaterialReturnReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<MaterialReturnReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<MaterialReturnReportPage> result = await handler.HandleAsync(new GetMaterialReturnReportQuery(kitchenId, fromDate, toDate, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(KitchenPermissions.Reports.View);

        // KX (FR-017.15): extras per meal, material, reason and charge; format=csv (needs export=true) returns the CSV.
        reports.MapGet("/extras", async (
            IQueryHandler<GetExtrasReportQuery, ExtrasReportPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? kitchenId = null, Guid? mealId = null, Guid? sponsorId = null, string? reason = null, string? charge = null,
            DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false, string? format = null) =>
        {
            bool csv = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
            if (!csv && format is not null && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
            {
                return Result.Failure(ReportErrors.FormatInvalid).ToProblem();
            }

            if ((export || csv) && !currentUser.HasPermission(KitchenPermissions.Reports.Export))
            {
                return Result.Failure<ExtrasReportPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<ExtrasReportPage> result = await handler.HandleAsync(
                new GetExtrasReportQuery(kitchenId, mealId, sponsorId, reason, charge, fromDate, toDate, csv ? 0 : page, csv ? 5000 : pageSize, export || csv), ct);
            return result.IsFailure ? result.ToProblem() : csv ? CsvFormat.File(ExtrasReportCsv.Render(result.Value!), "extras.csv") : Results.Ok(result.Value);
        }).RequirePermission(KitchenPermissions.Reports.View);

        app.MapGet("/api/kitchen-dashboard", async (
            IQueryHandler<GetKitchenDashboardQuery, KitchenDashboard> handler, CancellationToken ct, Guid? kitchenId = null) =>
        {
            Result<KitchenDashboard> result = await handler.HandleAsync(new GetKitchenDashboardQuery(kitchenId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Kitchen.Dashboard").RequirePermission(KitchenPermissions.Dashboard.View);
    }
}

/// <summary>KX: the extras report as CSV - every value through <see cref="KitchenCsvLabels"/>, cells through
/// <see cref="CsvFormat"/>. The value column is empty without <c>Kitchen.Costing.View</c> (redacted by the handler). At the
/// 5,000-row cap a last «تم اقتطاع النتائج» row says how many rows were left out (KXF-3/L8).</summary>
internal static class ExtrasReportCsv
{
    public static string Render(ExtrasReportPage page)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(CsvFormat.Row("الوجبة", "الصنف", "الوحدة", "السبب", "التحميل", "عدد المعتمد", "الكمية", "القيمة التقديرية",
            "مستلم بعد الإغلاق", "أُغلق الشراء ناقصًا", "أُلغي الشراء", "اقتراح تحديث الوصفة"));
        foreach (ExtrasReportRow r in page.Items)
        {
            sb.AppendLine(CsvFormat.Row(r.MealNameAr, r.ProductNameAr, r.UnitNameAr, KitchenCsvLabels.ExtraReason(r.Reason), KitchenCsvLabels.ExtraCharge(r.Charge),
                r.Extras, r.Quantity, r.Value, r.ReceivedAfterClose, r.ClosedShort, r.PurchaseCancelled, r.SuggestRecipeUpdate));
        }

        sb.AppendLine(CsvFormat.Row("الإجمالي", null, null, null, null, page.TotalExtras, page.TotalQuantity, page.TotalValue, null, null, null, null));
        // KXF-3 (L8): the export stops at 5,000 rows (the totals above still cover every row) - say so in the file.
        if (page.TotalCount > page.Items.Count)
        {
            sb.AppendLine(CsvFormat.Row(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"تم اقتطاع النتائج: {page.Items.Count} من {page.TotalCount} صف"), null, null, null, null, null, null, null, null, null, null, null));
        }

        return sb.ToString();
    }
}
