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

/// <summary>KV2-K10 (BRD §15): the kitchen reports under /api/kitchen/reports, gated Kitchen.Reports.View (the dashboard
/// Kitchen.Dashboard.View). Row reports page optionally (RV6: send <c>page</c> + <c>pageSize</c>, the total in X-Total-Count).
/// Money is null without Kitchen.Costing.View. FIX-K3: + meal-waste, write-offs, returns, store-stock, extras. FIX-K4: every row
/// report answers <c>?format=csv</c> (Kitchen.Reports.Export, checked before the query). RP-1, RP-2, RP-11, RP-12 and RP-16 are existing routes (see the contracts).</summary>
internal sealed class ReportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder r = app.MapGroup("/api/kitchen/reports").WithTags("Kitchen.Reports");

        r.MapGet("/dashboard", async (IQueryHandler<GetKitchenDashboardQuery, KitchenDashboard> handler, CancellationToken ct, Guid? kitchenId = null) =>
            (await handler.HandleAsync(new GetKitchenDashboardQuery(kitchenId), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Dashboard.View);
        r.MapGet("/season/{seasonId:guid}", async (Guid seasonId, IQueryHandler<GetSeasonReportQuery, SeasonReport> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSeasonReportQuery(seasonId), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Reports.View);

        // FIX-K1: «خطاب الكافل» - one season sponsor's letter (PDF / Word, the official letterhead), from the season report.
        r.MapGet("/season/{seasonId:guid}/letters/{supplierId:guid}", async (
            Guid seasonId, Guid supplierId, IQueryHandler<GetSponsorLetterQuery, SponsorLetterFile> handler, CancellationToken ct, string? format = null) =>
            (await handler.HandleAsync(new GetSponsorLetterQuery(seasonId, supplierId, format), ct))
                .Match(f => Results.File(f.Content, f.ContentType, f.FileName), e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Reports.View);

        r.MapGet("/sponsors/{supplierId:guid}", async (Guid supplierId, IQueryHandler<GetSponsorKitchenSummaryQuery, SponsorKitchenSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSponsorKitchenSummaryQuery(supplierId), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequireAnyPermission(KitchenPermissions.Production.View, KitchenPermissions.Seasons.View);

        r.MapGet("/missed", (IQueryHandler<GetMissedReportQuery, IReadOnlyList<MissedReportRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetMissedReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.Missed, "kitchen-missed", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/planning-history", (IQueryHandler<GetPlanningHistoryReportQuery, IReadOnlyList<PlanningHistoryRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetPlanningHistoryReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.PlanningHistory, "kitchen-planning-history", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/production-cost", (IQueryHandler<GetProductionCostReportQuery, IReadOnlyList<ProductionCostRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetProductionCostReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.ProductionCost, "kitchen-production-cost", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/materials", (IQueryHandler<GetMaterialsReportQuery, IReadOnlyList<MaterialsReconciliationRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetMaterialsReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.Materials, "kitchen-materials", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/production-time", (IQueryHandler<GetProductionTimeReportQuery, IReadOnlyList<ProductionTimeRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetProductionTimeReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.ProductionTime, "kitchen-production-time", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/production-requests", (IQueryHandler<GetRequestsReportQuery, IReadOnlyList<RequestReportRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetRequestsReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.Requests, "kitchen-production-requests", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/cost-per-serving", (IQueryHandler<GetCostPerServingReportQuery, IReadOnlyList<CostPerServingRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetCostPerServingReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.CostPerServing, "kitchen-cost-per-serving", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/transfers", (IQueryHandler<GetTransfersReportQuery, IReadOnlyList<TransferReportRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetTransfersReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.Transfers, "kitchen-transfers", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/meal-waste", (IQueryHandler<GetMealWasteReportQuery, IReadOnlyList<MealWasteReportRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetMealWasteReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.MealWaste, "kitchen-meal-waste", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/write-offs", (IQueryHandler<GetWriteOffReportQuery, IReadOnlyList<WriteOffReportRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetWriteOffReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.WriteOffs, "kitchen-write-offs", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/returns", (IQueryHandler<GetReturnReportQuery, IReadOnlyList<ReturnReportRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetReturnReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.Returns, "kitchen-returns", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/store-stock", (IQueryHandler<GetStoreStockReportQuery, IReadOnlyList<StoreStockReportRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetStoreStockReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.StoreStock, "kitchen-store-stock", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/extras", (IQueryHandler<GetExtraReportQuery, IReadOnlyList<ExtraReportRow>> h, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null,
            string? format = null) =>
            Rows(h, user, format, export => new GetExtraReportQuery(kitchenId, seasonId, mealId, from, to, export ? null : page, export ? null : pageSize), http,
                KitchenReportCsv.Extras, "kitchen-extras", ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/distribution", async (IQueryHandler<GetDistributionReportQuery, DistributionReport> h, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null) =>
            (await h.HandleAsync(new GetDistributionReportQuery(kitchenId, seasonId, mealId, from, to), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/expiry", async (IQueryHandler<GetExpiryReportQuery, ExpiryReport> h, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, int? withinHours = null) =>
            (await h.HandleAsync(new GetExpiryReportQuery(kitchenId, seasonId, mealId, withinHours), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequirePermission(KitchenPermissions.Reports.View);
    }

    /// <summary>FIX-K4: a row report as JSON (optional paging, X-Total-Count) or, with <c>?format=csv</c>, every row as a CSV file -
    /// which needs Kitchen.Reports.Export, checked BEFORE the query runs (403 <c>Report.ExportNotPermitted</c>); any other format
    /// is 400 <c>Report.FormatInvalid</c>. The export ignores page / pageSize.</summary>
    private static async Task<IResult> Rows<TQuery, TRow>(
        IQueryHandler<TQuery, IReadOnlyList<TRow>> handler, ICurrentUser user, string? format, Func<bool, TQuery> query, HttpContext http,
        IReadOnlyList<KitchenCsvColumn<TRow>> columns, string fileName, CancellationToken ct)
        where TQuery : IQuery<IReadOnlyList<TRow>>
    {
        bool export = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
        if (!export && format is not null && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(KitchenReportErrors.FormatInvalid).ToProblem();
        }

        if (export && !user.HasPermission(KitchenPermissions.Reports.Export))
        {
            return Result.Failure(KitchenReportErrors.ExportNotPermitted).ToProblem();
        }

        Result<IReadOnlyList<TRow>> result = await handler.HandleAsync(query(export), ct);
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        return export ? CsvFormat.File(KitchenReportCsv.Write(result.Value!, columns), $"{fileName}.csv") : ListResults.Ok(result.Value!, http);
    }
}
