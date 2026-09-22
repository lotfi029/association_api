using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>FR §17's thirteen reports plus FR-DSH-001's dashboard. Every report is gated by
/// <c>Inventory.Reports.View</c> only - <c>Inventory.Reports.Export</c> is a frontend-only gate
/// (the plan's own "the export button is absent, not disabled" framing; export itself is
/// client-side, never referenced server-side here). Default paging matches Hr's own convention:
/// <c>Page</c> zero-based, <c>PageSize</c> defaults to 50, capped implicitly by each handler's own
/// query shape.</summary>
internal sealed class ReportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder reports = app.MapGroup("/api/inventory/reports").WithTags("Inventory.Reports");

        reports.MapGet("/current-stock", async (
            IQueryHandler<GetCurrentStockReportQuery, CurrentStockListPage> handler, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, Guid? categoryId = null, Guid? productId = null, bool includeZero = false, int page = 0, int pageSize = 50) =>
        {
            Result<CurrentStockListPage> result = await handler.HandleAsync(new GetCurrentStockReportQuery(warehouseId, supplierId, categoryId, productId, includeZero, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/stock-movement", async (
            IQueryHandler<GetStockMovementReportQuery, StockMovementListPage> handler, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null, Guid? productId = null, string? transactionType = null, int page = 0, int pageSize = 50) =>
        {
            Result<StockMovementListPage> result = await handler.HandleAsync(new GetStockMovementReportQuery(fromDate, toDate, warehouseId, supplierId, productId, transactionType, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/low-stock", async (
            IQueryHandler<GetLowStockReportQuery, LowStockListPage> handler, CancellationToken ct,
            Guid? warehouseId = null, Guid? categoryId = null, int page = 0, int pageSize = 50) =>
        {
            Result<LowStockListPage> result = await handler.HandleAsync(new GetLowStockReportQuery(warehouseId, categoryId, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/expiring-stock", async (
            IQueryHandler<GetExpiringStockReportQuery, ExpiringStockListPage> handler, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, int? daysAhead = null, int page = 0, int pageSize = 50) =>
        {
            Result<ExpiringStockListPage> result = await handler.HandleAsync(new GetExpiringStockReportQuery(warehouseId, supplierId, daysAhead, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/supplier-history", async (
            IQueryHandler<GetSupplierHistoryReportQuery, SupplierHistoryListPage> handler, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, string? supplierType = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50) =>
        {
            Result<SupplierHistoryListPage> result = await handler.HandleAsync(new GetSupplierHistoryReportQuery(warehouseId, supplierId, supplierType, fromDate, toDate, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/distributions", async (
            IQueryHandler<GetDistributionReportQuery, DistributionReportListPage> handler, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null, Guid? productId = null, Guid? beneficiaryId = null, int page = 0, int pageSize = 50) =>
        {
            Result<DistributionReportListPage> result = await handler.HandleAsync(new GetDistributionReportQuery(fromDate, toDate, warehouseId, supplierId, productId, beneficiaryId, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/needs-fulfilment", async (
            IQueryHandler<GetNeedsFulfilmentReportQuery, NeedsFulfilmentListPage> handler, CancellationToken ct,
            DateOnly? evaluatedAt = null, Guid? caseTypeId = null, Guid? productId = null, int page = 0, int pageSize = 50) =>
        {
            Result<NeedsFulfilmentListPage> result = await handler.HandleAsync(new GetNeedsFulfilmentReportQuery(evaluatedAt, caseTypeId, productId, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/beneficiary-assistance", async (
            IQueryHandler<GetBeneficiaryAssistanceReportQuery, BeneficiaryAssistanceListPage> handler, CancellationToken ct,
            Guid beneficiaryId, Guid? warehouseId = null, Guid? supplierId = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50) =>
        {
            Result<BeneficiaryAssistanceListPage> result = await handler.HandleAsync(new GetBeneficiaryAssistanceReportQuery(beneficiaryId, warehouseId, supplierId, fromDate, toDate, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/aid-value", async (
            IQueryHandler<GetAidValueReportQuery, AidValueListPage> handler, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? categoryId = null, Guid? warehouseId = null, Guid? supplierId = null, int page = 0, int pageSize = 50) =>
        {
            Result<AidValueListPage> result = await handler.HandleAsync(new GetAidValueReportQuery(fromDate, toDate, categoryId, warehouseId, supplierId, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/adjustments", async (
            IQueryHandler<GetAdjustmentReportQuery, AdjustmentReportListPage> handler, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null, string? reason = null, int page = 0, int pageSize = 50) =>
        {
            Result<AdjustmentReportListPage> result = await handler.HandleAsync(new GetAdjustmentReportQuery(fromDate, toDate, warehouseId, supplierId, reason, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/transfers", async (
            IQueryHandler<GetTransferReportQuery, TransferReportListPage> handler, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null,
            Guid? sourceWarehouseId = null, Guid? destinationWarehouseId = null, string? status = null, int page = 0, int pageSize = 50) =>
        {
            Result<TransferReportListPage> result = await handler.HandleAsync(
                new GetTransferReportQuery(fromDate, toDate, warehouseId, supplierId, sourceWarehouseId, destinationWarehouseId, status, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/batch-traceability", async (
            IQueryHandler<GetBatchTraceabilityReportQuery, BatchTraceReport> handler, CancellationToken ct,
            Guid? batchId = null, Guid? productId = null, string? batchNumber = null) =>
        {
            Result<BatchTraceReport> result = await handler.HandleAsync(new GetBatchTraceabilityReportQuery(batchId, productId, batchNumber), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/supplier-catalogue", async (
            IQueryHandler<GetSupplierCatalogueReportQuery, SupplierCatalogueListPage> handler, CancellationToken ct,
            Guid? supplierId = null, string? supplierType = null, Guid? categoryId = null, Guid? productId = null, int page = 0, int pageSize = 50) =>
        {
            Result<SupplierCatalogueListPage> result = await handler.HandleAsync(new GetSupplierCatalogueReportQuery(supplierId, supplierType, categoryId, productId, page, pageSize), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        app.MapGet("/api/inventory/dashboard", async (
            IQueryHandler<GetInventoryDashboardQuery, InventoryDashboard> handler, CancellationToken ct) =>
        {
            Result<InventoryDashboard> result = await handler.HandleAsync(new GetInventoryDashboardQuery(), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Dashboard").RequirePermission(InventoryPermissions.Dashboard.View);
    }
}
