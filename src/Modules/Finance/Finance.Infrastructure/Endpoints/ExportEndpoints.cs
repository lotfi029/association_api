using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Authorization;
using BuildingBlocks.Web.Results;
using Finance.Contracts;
using Finance.Contracts.Exports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Finance.Infrastructure.Endpoints;

/// <summary>EXP-F: the documents chosen in a list of the finance, in one file. The PDF is for who reads the list; the sheet asks for
/// <c>Finance.Reports.Export</c> too, before anything is read. POST: the ids may be a hundred.</summary>
internal sealed class ExportEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        RouteGroupBuilder finance = app.MapGroup("/api/finance").WithTags("Finance.Exports").RequireRateLimiting(RateLimitPolicies.ExcelExport);

        finance.MapPost("/transactions/export", async (ExportRequest body, IQueryHandler<ExportTransactionsQuery, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportTransactionsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(FinancePermissions.Transactions.View);

        finance.MapPost("/loans/export", async (ExportRequest body, IQueryHandler<ExportLoansQuery, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportLoansQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(FinancePermissions.Loans.View);

        finance.MapPost("/reconciliations/export", async (ExportRequest body, IQueryHandler<ExportReconciliationsQuery, ExportFile> handler, HttpContext http, CancellationToken ct) =>
            (await handler.HandleAsync(new ExportReconciliationsQuery(body.Ids, body.Format), ct)).ToDownload(http))
            .RequirePermission(FinancePermissions.Reconciliation.View);
    }
}
