using System.Text;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Csv;
using BuildingBlocks.Web.Results;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SharedKernel;

namespace Inventory.Infrastructure.Endpoints;

/// <summary>
/// INV3 P5 (plan §P5): the stock reports (Reports.View) and the dashboard (Dashboard.View). Every report answers JSON, or CSV
/// with <c>?format=csv</c> - which needs <c>Inventory.Reports.Export</c>, checked here before the query runs (403
/// <c>Report.ExportNotPermitted</c>; any other format is 400). CSV cells go through <see cref="CsvFormat"/>.
/// </summary>
internal sealed class ReportEndpoints : IEndpoint
{
    private static readonly Error FormatInvalid = Error.BadRequest("Report.FormatInvalid", "The format must be json or csv.");

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder r = app.MapGroup("/api/inventory/reports").WithTags("Inventory.Reports");

        r.MapGet("/stock-ledger", async (
            IQueryHandler<GetStockLedgerQuery, StockLedgerReport> handler, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? itemId = null, Guid? templateId = null, Guid? warehouseId = null, string? voucherType = null, DateOnly? from = null, DateOnly? to = null,
            int? page = null, int? pageSize = null, string? format = null, string? sort = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetStockLedgerQuery(itemId, templateId, warehouseId, voucherType, from, to, page, pageSize, export, sort), ct),
                rep => Csv.Ledger(rep, newestFirst: ReportSort.Parse(sort) is { Descending: true }), "stock-ledger", rep => http.Response.Headers["X-Total-Count"] = rep.TotalCount.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            // INV3-W AF-7: the ledger replaced /transactions, so Transactions.View still reads it (the Storekeeper).
            .RequireAnyPermission(InventoryPermissions.Reports.View, InventoryPermissions.Transactions.View);

        r.MapGet("/stock-balance", async (
            IQueryHandler<GetStockBalanceQuery, StockBalanceReport> handler, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, Guid? groupId = null, bool belowMinimum = false, string? groupBy = null, DateOnly? asOf = null,
            int? page = null, int? pageSize = null, string? format = null, Guid[]? itemIds = null, string? sort = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetStockBalanceQuery(warehouseId, groupId, belowMinimum, groupBy, asOf, page, pageSize, export, itemIds, sort), ct),
                Csv.Balance, "stock-balance", rep => http.Response.Headers["X-Total-Count"] = rep.TotalCount.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            // INV3-W AF-7: the balances replaced /stock, so Stock.View still reads them (the Storekeeper, and retirement lines).
            .RequireAnyPermission(InventoryPermissions.Reports.View, InventoryPermissions.Stock.View);

        r.MapGet("/low-stock", async (
            IQueryHandler<GetLowStockQuery, IReadOnlyList<LowStockRow>> handler, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? warehouseId = null, int? page = null, int? pageSize = null, string? format = null, string? sort = null, Guid[]? itemIds = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetLowStockQuery(warehouseId, page, pageSize, export, sort, itemIds), ct), Csv.LowStock, "low-stock",
                rows => ListResults.WriteTotal(rows, http)))
            // INV3-W AF-7: as the balances.
            .RequireAnyPermission(InventoryPermissions.Reports.View, InventoryPermissions.Stock.View);

        r.MapGet("/issues-by-family", async (
            IQueryHandler<GetIssuesByFamilyQuery, IReadOnlyList<IssuesByFamilyRow>> handler, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? familyId = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null, string? format = null, string? sort = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetIssuesByFamilyQuery(familyId, from, to, page, pageSize, export, sort), ct), Csv.Issues, "issues-by-family",
                rows => ListResults.WriteTotal(rows, http)))
            .RequirePermission(InventoryPermissions.Reports.View);

        r.MapGet("/receipts-by-supplier", async (
            IQueryHandler<GetReceiptsBySupplierQuery, IReadOnlyList<ReceiptsBySupplierRow>> handler, ICurrentUser user, HttpContext http, CancellationToken ct,
            Guid? supplierId = null, string? kind = null, DateOnly? from = null, DateOnly? to = null, int? page = null, int? pageSize = null, string? format = null,
            string? sort = null) =>
            await Respond(user, format, export => handler.HandleAsync(new GetReceiptsBySupplierQuery(supplierId, kind, from, to, page, pageSize, export, sort), ct), Csv.Receipts,
                "receipts-by-supplier", rows => ListResults.WriteTotal(rows, http)))
            .RequirePermission(InventoryPermissions.Reports.View);

        app.MapGet("/api/inventory/dashboard", async (IQueryHandler<GetInventoryDashboardQuery, InventoryDashboard> handler, CancellationToken ct, Guid? warehouseId = null) =>
        {
            Result<InventoryDashboard> result = await handler.HandleAsync(new GetInventoryDashboardQuery(warehouseId), ct);
            return result.Match(Results.Ok, e => e.ToProblem());
        }).RequirePermission(InventoryPermissions.Dashboard.View).WithTags("Inventory.Reports");
    }

    private static async Task<IResult> Respond<T>(
        ICurrentUser user, string? format, Func<bool, Task<Result<T>>> run, Func<T, string> csv, string name, Action<T>? onJson)
    {
        bool export = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
        if (!export && format is not null && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(FormatInvalid).ToProblem();
        }

        if (export && !user.HasPermission(InventoryPermissions.Reports.Export))
        {
            return Result.Failure(ReportErrors.ExportNotPermitted).ToProblem();
        }

        Result<T> result = await run(export);
        if (result.IsFailure)
        {
            return result.ToProblem();
        }

        if (export)
        {
            return CsvFormat.File(csv(result.Value!), $"{name}.csv");
        }

        onJson?.Invoke(result.Value!);
        return Results.Ok(result.Value);
    }

    private static class Csv
    {
        /// <summary>The opening balance stands before the oldest row: first in the file, or last when the newest row is first.</summary>
        public static string Ledger(StockLedgerReport r, bool newestFirst)
        {
            var sb = new StringBuilder(CsvFormat.Row("التاريخ", "نوع الحركة", "رقم المستند", "كود الصنف", "الصنف", "المخزن", "الكمية", "سعر الوارد", "سعر التقييم", "فرق القيمة", "الرصيد بعد", "القيمة بعد", "عكس"));
            string? opening = r.OpeningQty is { } oq
                ? CsvFormat.Row(null, "رصيد افتتاحي", null, null, null, null, oq, null, null, r.OpeningValue, null, null, null) : null;
            if (opening is not null && !newestFirst)
            {
                sb.Append('\n').Append(opening);
            }

            foreach (StockLedgerRow x in r.Rows)
            {
                sb.Append('\n').Append(CsvFormat.Row(x.PostingDate, x.VoucherTypeAr, x.VoucherNo, x.ItemCode, x.ItemNameAr, x.WarehouseNameAr, x.Qty, x.IncomingRate,
                    x.ValuationRate, x.ValueDifference, x.QtyAfter, x.ValueAfter, x.IsReversal));
            }

            if (opening is not null && newestFirst)
            {
                sb.Append('\n').Append(opening);
            }

            return sb.ToString();
        }

        public static string Balance(StockBalanceReport r) => string.Join('\n', new[] { CsvFormat.Row("الكود", "الاسم", "الكمية", "القيمة", "السعر", "الحد الأدنى", "تحت الحد") }
            .Concat(r.Rows.Select(x => CsvFormat.Row(x.Code, x.NameAr, x.Qty, x.Value, x.Rate, x.MinQty, x.BelowMinimum))));

        public static string LowStock(IReadOnlyList<LowStockRow> rows) => string.Join('\n', new[] { CsvFormat.Row("كود الصنف", "الصنف", "المخزن", "الرصيد", "الحد الأدنى", "العجز") }
            .Concat(rows.Select(x => CsvFormat.Row(x.ItemCode, x.ItemNameAr, x.WarehouseNameAr, x.Qty, x.MinQty, x.Shortfall))));

        public static string Issues(IReadOnlyList<IssuesByFamilyRow> rows) => string.Join('\n', new[] { CsvFormat.Row("رقم المستفيد", "المستفيد", "عدد أذون الصرف", "الكمية الصافية", "القيمة الصافية") }
            .Concat(rows.Select(x => CsvFormat.Row(x.FamilyNumber, x.FamilyNameAr, x.Documents, x.Qty, x.Value))));

        public static string Receipts(IReadOnlyList<ReceiptsBySupplierRow> rows) => string.Join('\n', new[] { CsvFormat.Row("المورد / المتبرع", "النوع", "عدد الأذون", "الكمية الصافية", "القيمة الصافية") }
            .Concat(rows.Select(x => CsvFormat.Row(x.SupplierNameAr, x.KindAr, x.Documents, x.Qty, x.Value))));
    }
}
