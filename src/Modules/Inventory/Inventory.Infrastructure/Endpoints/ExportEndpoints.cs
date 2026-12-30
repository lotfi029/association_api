using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Exports;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>EXP-C: one file of the documents chosen in a list (<c>{ ids, format: "pdf" | "xlsx" }</c>). POST only because the ids do not fit an
/// address: nothing is written. Each opens for who may open its list; the handler reads every document through its own single read (404
/// outside the scope) and asks for <c>Inventory.Reports.Export</c> before it reads for a sheet.</summary>
internal sealed class ExportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/inventory/documents/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportDocumentsQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportDocumentsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequireAnyPermission(InventoryPermissions.StockEntries.View, InventoryPermissions.StockCounts.View, InventoryPermissions.OpeningBalances.View)
            .RequireRateLimiting(RateLimitPolicies.ExcelExport)
            .WithTags("Inventory.Documents");

        app.MapPost("/api/inventory/purchase-orders/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportPurchaseOrdersQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportPurchaseOrdersQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequireAnyPermission(InventoryPermissions.PurchaseOrders.View, KitchenPermissions.Purchases.Receive, KitchenPermissions.MaterialRequests.Submit, KitchenPermissions.Purchases.Manage)
            .RequireRateLimiting(RateLimitPolicies.ExcelExport)
            .WithTags("Inventory.PurchaseOrders");

        app.MapPost("/api/inventory/lendings/export", async (
            ExportRequest body, HttpContext http, IQueryHandler<ExportLendingsQuery, ExportFile> handler, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportLendingsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(InventoryPermissions.Lending.View)
            .RequireRateLimiting(RateLimitPolicies.ExcelExport)
            .WithTags("Inventory.Lending");
    }
}
