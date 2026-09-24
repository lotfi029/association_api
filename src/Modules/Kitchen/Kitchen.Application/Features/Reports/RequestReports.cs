using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetRequestFulfilmentReportValidator : AbstractValidator<GetRequestFulfilmentReportQuery>
{
    public GetRequestFulfilmentReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>Kitchen.Reports.View/.Export. Every material request line, with its own
/// RequestedQty/IssuedQty (K5's own event-driven growth) and the header's own current status -
/// filtered by the request's own <c>CreatedAtUtc</c> when a date range is given.</summary>
internal sealed class GetRequestFulfilmentReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetRequestFulfilmentReportQuery, RequestFulfilmentReportPage>
{
    public async Task<Result<RequestFulfilmentReportPage>> HandleAsync(GetRequestFulfilmentReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Requests.MaterialRequest> requests = db.MaterialRequests.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            requests = requests.Where(r => r.KitchenId == kitchenId);
        }

        // KFIX-1/F3: Cairo local midnight, not naive UTC midnight.
        if (query.FromDate is { } fromDate)
        {
            requests = requests.Where(r => r.CreatedAtUtc >= OrganizationCalendar.LocalDayStartUtc(fromDate));
        }

        if (query.ToDate is { } toDate)
        {
            requests = requests.Where(r => r.CreatedAtUtc < OrganizationCalendar.LocalDayStartUtc(toDate.AddDays(1)));
        }

        // H17/N9/INV-FIX-4's own caution: materialize the raw joined rows first, then order/page
        // in memory - see K10's own CLAUDE.md corrections for the live-found error.
        List<RequestFulfilmentReportRow> rows = await db.MaterialRequestLines
            .Join(requests, l => l.RequestId, r => r.Id, (l, r) => new { Line = l, Request = r })
            .Select(x => new RequestFulfilmentReportRow(
                x.Request.Id, x.Request.Number, x.Request.KitchenId, x.Line.ProductId, x.Line.RequestedQty, x.Line.IssuedQty, x.Request.Status.ToString()))
            .ToListAsync(ct);

        List<RequestFulfilmentReportRow> ordered = [.. rows.OrderByDescending(r => r.Number)];
        int totalCount = ordered.Count;
        List<RequestFulfilmentReportRow> items = [.. ordered.Skip(query.Page * query.PageSize).Take(query.PageSize)];

        return Result.Success(new RequestFulfilmentReportPage(items, totalCount));
    }
}
