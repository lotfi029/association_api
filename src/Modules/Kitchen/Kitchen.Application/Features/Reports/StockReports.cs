using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetKitchenStockReportValidator : AbstractValidator<GetKitchenStockReportQuery>
{
    public GetKitchenStockReportValidator() => this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
}

/// <summary>Kitchen.Reports.View/.Export.</summary>
internal sealed class GetKitchenStockReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenStockReportQuery, KitchenStockReportPage>
{
    public async Task<Result<KitchenStockReportPage>> HandleAsync(GetKitchenStockReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Stock.KitchenStock> stock = db.KitchenStock.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            stock = stock.Where(s => s.KitchenId == kitchenId);
        }

        if (query.ProductId is { } productId)
        {
            stock = stock.Where(s => s.ProductId == productId);
        }

        int totalCount = await stock.CountAsync(ct);

        var rows = await stock
            .OrderBy(s => s.KitchenId).ThenBy(s => s.ProductId).ThenBy(s => s.SourceBatchId).ThenBy(s => s.WarehouseId)
            .Skip(query.Page * query.PageSize).Take(query.PageSize)
            .Select(s => new { s.KitchenId, s.ProductId, s.SourceBatchId, s.WarehouseId, s.Quantity, s.BatchNumber, s.ExpiryDate })
            .ToListAsync(ct);

        DateOnly asOf = OrganizationCalendar.Today(timeProvider);
        List<KitchenStockReportRow> items = [.. rows.Select(s => new KitchenStockReportRow(
            s.KitchenId, s.ProductId, s.SourceBatchId, s.WarehouseId, s.Quantity, s.BatchNumber, s.ExpiryDate,
            s.ExpiryDate is { } expiry && expiry < asOf))];

        return Result.Success(new KitchenStockReportPage(items, totalCount));
    }
}

internal sealed class GetConsumptionReportValidator : AbstractValidator<GetConsumptionReportQuery>
{
    public GetConsumptionReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>Kitchen.Reports.View/.Export. Sums <see cref="KitchenStockTransactionType.Consumed"/>
/// rows (K7's own Produce writes these) per (kitchen, product), within an optional date range.</summary>
internal sealed class GetConsumptionReportHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetConsumptionReportQuery, ConsumptionReportPage>
{
    public async Task<Result<ConsumptionReportPage>> HandleAsync(GetConsumptionReportQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Stock.KitchenStockTransaction> transactions = db.KitchenStockTransactions.ApplyKitchenScope(kitchenContext)
            .Where(t => t.TransactionType == KitchenStockTransactionType.Consumed);

        if (query.KitchenId is { } kitchenId)
        {
            transactions = transactions.Where(t => t.KitchenId == kitchenId);
        }

        if (query.ProductId is { } productId)
        {
            transactions = transactions.Where(t => t.ProductId == productId);
        }

        // KFIX-1/F3: Cairo local midnight, not naive UTC midnight (INV-FIX-4/B7's own bug class,
        // reintroduced here and now fixed the same way).
        if (query.FromDate is { } fromDate)
        {
            transactions = transactions.Where(t => t.TransactionDate >= OrganizationCalendar.LocalDayStartUtc(fromDate));
        }

        if (query.ToDate is { } toDate)
        {
            transactions = transactions.Where(t => t.TransactionDate < OrganizationCalendar.LocalDayStartUtc(toDate.AddDays(1)));
        }

        // H17/N9/INV-FIX-4's own caution, applied preemptively (found live regardless - see
        // CLAUDE.md's K10 corrections): ordering an IQueryable<TCustomRecord> that already came
        // from a GroupBy().Select(new Row(...)) projection fails to translate. Materialize the
        // raw grouped shape first, then order/page in memory.
        List<ConsumptionReportRow> grouped = await transactions
            .GroupBy(t => new { t.KitchenId, t.ProductId })
            .Select(g => new ConsumptionReportRow(g.Key.KitchenId, g.Key.ProductId, -g.Sum(t => t.Quantity)))
            .ToListAsync(ct);

        List<ConsumptionReportRow> ordered = [.. grouped.OrderByDescending(r => r.TotalConsumed).ThenBy(r => r.ProductId)];
        int totalCount = ordered.Count;
        List<ConsumptionReportRow> items = [.. ordered.Skip(query.Page * query.PageSize).Take(query.PageSize)];

        return Result.Success(new ConsumptionReportPage(items, totalCount));
    }
}
