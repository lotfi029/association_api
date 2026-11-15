using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>KV2-K10 (BRD §15): the kitchen reports under /api/kitchen/reports, gated Kitchen.Reports.View (the dashboard
/// Kitchen.Dashboard.View). Row reports page optionally (RV6: send <c>page</c> + <c>pageSize</c>, the total in X-Total-Count).
/// Money is null without Kitchen.Costing.View. RP-1, RP-2, RP-11, RP-12 and RP-16 are existing routes (see the contracts).</summary>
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

        r.MapGet("/sponsors/{supplierId:guid}", async (Guid supplierId, IQueryHandler<GetSponsorKitchenSummaryQuery, SponsorKitchenSummary> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new GetSponsorKitchenSummaryQuery(supplierId), ct)).Match(Results.Ok, e => e.ToProblem()))
            .RequireAnyPermission(KitchenPermissions.Production.View, KitchenPermissions.Seasons.View);

        r.MapGet("/missed", (IQueryHandler<GetMissedReportQuery, IReadOnlyList<MissedReportRow>> h, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            List(h, new GetMissedReportQuery(kitchenId, seasonId, mealId, from, to, page, pageSize), http, ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/planning-history", (IQueryHandler<GetPlanningHistoryReportQuery, IReadOnlyList<PlanningHistoryRow>> h, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            List(h, new GetPlanningHistoryReportQuery(kitchenId, seasonId, mealId, from, to, page, pageSize), http, ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/production-cost", (IQueryHandler<GetProductionCostReportQuery, IReadOnlyList<ProductionCostRow>> h, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            List(h, new GetProductionCostReportQuery(kitchenId, seasonId, mealId, from, to, page, pageSize), http, ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/materials", (IQueryHandler<GetMaterialsReportQuery, IReadOnlyList<MaterialsReconciliationRow>> h, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            List(h, new GetMaterialsReportQuery(kitchenId, seasonId, mealId, from, to, page, pageSize), http, ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/production-time", (IQueryHandler<GetProductionTimeReportQuery, IReadOnlyList<ProductionTimeRow>> h, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            List(h, new GetProductionTimeReportQuery(kitchenId, seasonId, mealId, from, to, page, pageSize), http, ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/production-requests", (IQueryHandler<GetRequestsReportQuery, IReadOnlyList<RequestReportRow>> h, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            List(h, new GetRequestsReportQuery(kitchenId, seasonId, mealId, from, to, page, pageSize), http, ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/cost-per-serving", (IQueryHandler<GetCostPerServingReportQuery, IReadOnlyList<CostPerServingRow>> h, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            List(h, new GetCostPerServingReportQuery(kitchenId, seasonId, mealId, from, to, page, pageSize), http, ct))
            .RequirePermission(KitchenPermissions.Reports.View);
        r.MapGet("/transfers", (IQueryHandler<GetTransfersReportQuery, IReadOnlyList<TransferReportRow>> h, HttpContext http, CancellationToken ct,
            Guid? kitchenId = null, Guid? seasonId = null, Guid? mealId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null) =>
            List(h, new GetTransfersReportQuery(kitchenId, seasonId, mealId, from, to, page, pageSize), http, ct))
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

    private static async Task<IResult> List<TQuery, TRow>(IQueryHandler<TQuery, IReadOnlyList<TRow>> handler, TQuery query, HttpContext http, CancellationToken ct)
        where TQuery : IQuery<IReadOnlyList<TRow>>
    {
        Result<IReadOnlyList<TRow>> result = await handler.HandleAsync(query, ct);
        return result.Match(rows => ListResults.Ok(rows, http), e => e.ToProblem());
    }
}
