using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Kitchen.Contracts;
using Kitchen.Contracts.Exports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Kitchen.Infrastructure.Endpoints;

/// <summary>EXP-K: one file of the records chosen in a list (<c>{ ids, format: "pdf" | "xlsx" }</c>). POST only because the ids do not fit an
/// address: nothing is written. Each opens for who may open its list; a sheet asks for <c>Kitchen.Reports.Export</c> too, before anything
/// is read. The kitchen's purchase orders are the inventory's (<c>POST /api/inventory/purchase-orders/export</c>).</summary>
internal sealed class ExportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder k = app.MapGroup("/api/kitchen").WithTags("Kitchen.Export").RequireRateLimiting(RateLimitPolicies.ExcelExport);

        k.MapPost("/production-lines/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportProductionLinesQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportProductionLinesQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(KitchenPermissions.Production.View);

        k.MapPost("/material-requests/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportMaterialRequestsQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportMaterialRequestsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(KitchenPermissions.MaterialRequests.View);

        k.MapPost("/transfers/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportKitchenTransfersQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportKitchenTransfersQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(KitchenPermissions.Deliveries.View);

        k.MapPost("/material-out/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportMaterialOutQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportMaterialOutQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequireAnyPermission(KitchenPermissions.MaterialReturns.View, KitchenPermissions.MaterialWriteOffs.View);

        k.MapPost("/meal-batches/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportMealBatchesQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportMealBatchesQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(KitchenPermissions.Stock.View);

        k.MapPost("/meal-distributions/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportMealDistributionsQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportMealDistributionsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(KitchenPermissions.MealDistributions.View);

        k.MapPost("/meal-waste/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportMealWasteQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportMealWasteQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(KitchenPermissions.MealWaste.View);
    }
}
