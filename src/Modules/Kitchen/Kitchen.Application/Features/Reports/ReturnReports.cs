using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetMaterialReturnReportValidator : AbstractValidator<GetMaterialReturnReportQuery>
{
    public GetMaterialReturnReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>Kitchen.Reports.View/.Export. Every line of a Confirmed material return (K6b).</summary>
internal sealed class GetMaterialReturnReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMaterialReturnReportQuery, MaterialReturnReportPage>
{
    public async Task<Result<MaterialReturnReportPage>> HandleAsync(GetMaterialReturnReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Returns.KitchenMaterialReturn> returns = db.KitchenMaterialReturns.ApplyKitchenScope(kitchenContext)
            .Where(r => r.Status == DocumentStatus.Confirmed);

        if (query.KitchenId is { } kitchenId)
        {
            returns = returns.Where(r => r.KitchenId == kitchenId);
        }

        // KFIX-1/F3+F8: filter on the CONFIRMATION ledger row's own TransactionDate (Cairo local
        // midnight, via OrganizationCalendar), not the header's CreatedAtUtc (when the Draft was
        // authored) - a per-document EXISTS against KitchenStockTransactions, never a join, since
        // a join would multiply report rows (one ledger row per LINE, not per document).
        if (query.FromDate is { } fromDate || query.ToDate is { } toDate)
        {
            DateTime? fromUtc = query.FromDate is { } fd ? OrganizationCalendar.LocalDayStartUtc(fd) : null;
            DateTime? toUtc = query.ToDate is { } td ? OrganizationCalendar.LocalDayStartUtc(td.AddDays(1)) : null;
            returns = returns.Where(r => db.KitchenStockTransactions.Any(t =>
                t.SourceDocumentType == nameof(KitchenMaterialReturn) && t.SourceDocumentId == r.Id
                && (fromUtc == null || t.TransactionDate >= fromUtc)
                && (toUtc == null || t.TransactionDate < toUtc)));
        }

        // H17/N9/INV-FIX-4's own caution: materialize the raw joined rows first, then order/page
        // in memory - see K10's own CLAUDE.md corrections for the live-found error.
        List<MaterialReturnReportRow> rows = await db.KitchenMaterialReturnLines
            .Join(returns, l => l.ReturnId, r => r.Id, (l, r) => new { Line = l, Return = r })
            .Select(x => new MaterialReturnReportRow(
                x.Return.Id, x.Return.Number, x.Return.KitchenId, x.Line.ProductId, x.Line.SourceBatchId, x.Line.WarehouseId, x.Line.Quantity, x.Return.Status.ToString()))
            .ToListAsync(ct);

        List<MaterialReturnReportRow> ordered = [.. rows.OrderByDescending(r => r.Number)];
        int totalCount = ordered.Count;
        List<MaterialReturnReportRow> items = [.. ordered.Skip(query.Page * query.PageSize).Take(query.PageSize)];

        return Result.Success(new MaterialReturnReportPage(items, totalCount));
    }
}
