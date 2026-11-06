using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Contracts.Stock;
using Kitchen.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>N2's own minimal slice - see <see cref="GetStockQuery"/>'s doc comment for why this
/// exists now rather than waiting for N9. INV-FIX-5/H6 added the sibling ledger reads
/// (<c>/transactions</c>, <c>/batches</c>) here rather than a new file - all three are the same
/// class of "read the current physical state directly", not a report.</summary>
internal sealed class StockEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/inventory/stock", async (
            IQueryHandler<GetStockQuery, StockListPage> handler, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, int page = 0, int pageSize = 20, string? kind = null, Guid? productId = null) =>
        {
            Result<StockListPage> result = await handler.HandleAsync(new GetStockQuery(warehouseId, supplierId, page, pageSize, kind, productId), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Stock").RequireAnyPermission(InventoryPermissions.Stock.View, KitchenPermissions.Store.View);

        // INV-FIX-5/H6: Inventory.Transactions.View's own read - the identical ledger query
        // GetStockMovementReportQuery already serves under Inventory.Reports.View (ReportEndpoints'
        // own /reports/stock-movement), reused here under a narrower permission for a caller who
        // should see their own warehouse's transaction history without needing Reports access.
        app.MapGet("/api/inventory/transactions", async (
            IQueryHandler<GetStockMovementReportQuery, StockMovementListPage> handler, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null,
            Guid? productId = null, string? transactionType = null, int page = 0, int pageSize = 20, string? kind = null) =>
        {
            Result<StockMovementListPage> result = await handler.HandleAsync(
                new GetStockMovementReportQuery(fromDate, toDate, warehouseId, supplierId, productId, transactionType, page, pageSize, Kind: kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Transactions").RequireAnyPermission(InventoryPermissions.Transactions.View, KitchenPermissions.Store.View);

        app.MapGet("/api/inventory/batches", async (
            IQueryHandler<GetBatchesQuery, BatchListPage> handler, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, int page = 0, int pageSize = 20, string? kind = null) =>
        {
            Result<BatchListPage> result = await handler.HandleAsync(new GetBatchesQuery(warehouseId, supplierId, page, pageSize, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Batches").RequireAnyPermission(InventoryPermissions.Batches.View, KitchenPermissions.Store.View);
    }
}
