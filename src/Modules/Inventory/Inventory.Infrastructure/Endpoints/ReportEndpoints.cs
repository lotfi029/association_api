using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>FR §17's thirteen reports plus FR-DSH-001's dashboard. Every report is gated by
/// <c>Inventory.Reports.View</c>; a caller passing <c>export=true</c> additionally needs
/// <c>Inventory.Reports.Export</c> (INV-FIX-5/H6 - reversing N9's own "Export is a frontend-only
/// gate" decision, since a caller who can only reach <c>Reports.View</c> must not be able to pull
/// the export-sized page just by setting the flag on the request). Default paging matches Hr's
/// own convention: <c>Page</c> zero-based, <c>PageSize</c> defaults to 50, capped at 200 normally
/// and 5000 when exporting (<c>ApplyExportAwarePagingRules</c>, checked per query, not per
/// route).</summary>
internal sealed class ReportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder reports = app.MapGroup("/api/inventory/reports").WithTags("Inventory.Reports");

        reports.MapGet("/current-stock", async (
            IQueryHandler<GetCurrentStockReportQuery, CurrentStockListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, Guid? categoryId = null, Guid? productId = null, bool includeZero = false, int page = 0, int pageSize = 50, bool export = false, string? kind = null) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<CurrentStockListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<CurrentStockListPage> result = await handler.HandleAsync(new GetCurrentStockReportQuery(warehouseId, supplierId, categoryId, productId, includeZero, page, pageSize, export, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/stock-movement", async (
            IQueryHandler<GetStockMovementReportQuery, StockMovementListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null, Guid? productId = null, string? transactionType = null, int page = 0, int pageSize = 50, bool export = false, string? kind = null) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<StockMovementListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<StockMovementListPage> result = await handler.HandleAsync(new GetStockMovementReportQuery(fromDate, toDate, warehouseId, supplierId, productId, transactionType, page, pageSize, export, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/low-stock", async (
            IQueryHandler<GetLowStockReportQuery, LowStockListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? warehouseId = null, Guid? categoryId = null, int page = 0, int pageSize = 50, bool export = false, string? kind = null) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<LowStockListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<LowStockListPage> result = await handler.HandleAsync(new GetLowStockReportQuery(warehouseId, categoryId, page, pageSize, export, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/expiring-stock", async (
            IQueryHandler<GetExpiringStockReportQuery, ExpiringStockListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, int? daysAhead = null, int page = 0, int pageSize = 50, bool export = false, string? kind = null) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<ExpiringStockListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<ExpiringStockListPage> result = await handler.HandleAsync(new GetExpiringStockReportQuery(warehouseId, supplierId, daysAhead, page, pageSize, export, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/supplier-history", async (
            IQueryHandler<GetSupplierHistoryReportQuery, SupplierHistoryListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? warehouseId = null, Guid? supplierId = null, string? supplierType = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false, string? kind = null) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<SupplierHistoryListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<SupplierHistoryListPage> result = await handler.HandleAsync(new GetSupplierHistoryReportQuery(warehouseId, supplierId, supplierType, fromDate, toDate, page, pageSize, export, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/distributions", async (
            IQueryHandler<GetDistributionReportQuery, DistributionReportListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null, Guid? productId = null, Guid? beneficiaryId = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<DistributionReportListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<DistributionReportListPage> result = await handler.HandleAsync(new GetDistributionReportQuery(fromDate, toDate, warehouseId, supplierId, productId, beneficiaryId, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/needs-fulfilment", async (
            IQueryHandler<GetNeedsFulfilmentReportQuery, NeedsFulfilmentListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            DateOnly? evaluatedAt = null, Guid? caseTypeId = null, Guid? productId = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<NeedsFulfilmentListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<NeedsFulfilmentListPage> result = await handler.HandleAsync(new GetNeedsFulfilmentReportQuery(evaluatedAt, caseTypeId, productId, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/beneficiary-assistance", async (
            IQueryHandler<GetBeneficiaryAssistanceReportQuery, BeneficiaryAssistanceListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid beneficiaryId, Guid? warehouseId = null, Guid? supplierId = null, DateOnly? fromDate = null, DateOnly? toDate = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<BeneficiaryAssistanceListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<BeneficiaryAssistanceListPage> result = await handler.HandleAsync(new GetBeneficiaryAssistanceReportQuery(beneficiaryId, warehouseId, supplierId, fromDate, toDate, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/aid-value", async (
            IQueryHandler<GetAidValueReportQuery, AidValueListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? categoryId = null, Guid? warehouseId = null, Guid? supplierId = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<AidValueListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<AidValueListPage> result = await handler.HandleAsync(new GetAidValueReportQuery(fromDate, toDate, categoryId, warehouseId, supplierId, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/adjustments", async (
            IQueryHandler<GetAdjustmentReportQuery, AdjustmentReportListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null, string? reason = null, int page = 0, int pageSize = 50, bool export = false, string? kind = null) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<AdjustmentReportListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<AdjustmentReportListPage> result = await handler.HandleAsync(new GetAdjustmentReportQuery(fromDate, toDate, warehouseId, supplierId, reason, page, pageSize, export, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/transfers", async (
            IQueryHandler<GetTransferReportQuery, TransferReportListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            DateOnly? fromDate = null, DateOnly? toDate = null, Guid? warehouseId = null, Guid? supplierId = null,
            Guid? sourceWarehouseId = null, Guid? destinationWarehouseId = null, string? status = null, int page = 0, int pageSize = 50, bool export = false, string? kind = null) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<TransferReportListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<TransferReportListPage> result = await handler.HandleAsync(
                new GetTransferReportQuery(fromDate, toDate, warehouseId, supplierId, sourceWarehouseId, destinationWarehouseId, status, page, pageSize, export, kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/batch-traceability", async (
            IQueryHandler<GetBatchTraceabilityReportQuery, BatchTraceReport> handler, HttpContext http, CancellationToken ct,
            Guid? batchId = null, Guid? productId = null, string? batchNumber = null, int? page = null, int? pageSize = null) =>
        {
            Result<BatchTraceReport> result = await handler.HandleAsync(new GetBatchTraceabilityReportQuery(batchId, productId, batchNumber, page, pageSize), ct);
            return result.Match(r =>
            {
                ListResults.WriteTotal(r.Transactions, http); // RV6 (INV-F7)
                return Results.Ok(r);
            }, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        reports.MapGet("/supplier-catalogue", async (
            IQueryHandler<GetSupplierCatalogueReportQuery, SupplierCatalogueListPage> handler, ICurrentUser currentUser, CancellationToken ct,
            Guid? supplierId = null, string? supplierType = null, Guid? categoryId = null, Guid? productId = null, int page = 0, int pageSize = 50, bool export = false) =>
        {
            if (export && !currentUser.HasPermission(InventoryPermissions.Reports.Export))
            {
                return Result.Failure<SupplierCatalogueListPage>(ReportErrors.ExportNotPermitted).ToProblem();
            }

            Result<SupplierCatalogueListPage> result = await handler.HandleAsync(new GetSupplierCatalogueReportQuery(supplierId, supplierType, categoryId, productId, page, pageSize, export), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).RequirePermission(InventoryPermissions.Reports.View);

        app.MapGet("/api/inventory/dashboard", async (
            IQueryHandler<GetInventoryDashboardQuery, InventoryDashboard> handler, CancellationToken ct, string? kind = null) =>
        {
            Result<InventoryDashboard> result = await handler.HandleAsync(new GetInventoryDashboardQuery(kind), ct);
            return result.Match(Results.Ok, r => r.ToProblem());
        }).WithTags("Inventory.Dashboard").RequirePermission(InventoryPermissions.Dashboard.View);
    }
}
