using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Application.Features.Meals;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetMealsBySponsorReportValidator : AbstractValidator<GetMealsBySponsorReportQuery>
{
    public GetMealsBySponsorReportValidator()
    {
        this.ApplyExportAwarePagingRules(q => q.Page, q => q.PageSize, q => q.Export);
        this.ApplyDateRangeRules(q => q.FromDate, q => q.ToDate);
    }
}

/// <summary>Kitchen.Reports.View/.Export. KS-A2 (P3): produced orders (by <c>ProductionDate</c>, a local
/// date - no UTC conversion needed) grouped by the sponsor their meal batch carries; distributed and wasted
/// come from the meal ledger of those batches. Grouped in memory (K10's materialize-then-order rule) -
/// the row count is the number of sponsors, small by nature. Sponsor names are resolved server-side
/// (kitchen roles hold no <c>Suppliers.View</c>).</summary>
internal sealed class GetMealsBySponsorReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers)
    : IQueryHandler<GetMealsBySponsorReportQuery, MealsBySponsorReportPage>
{
    public const string NoSponsorAr = "بدون راعٍ";

    public async Task<Result<MealsBySponsorReportPage>> HandleAsync(GetMealsBySponsorReportQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionOrder> orders = db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.Status == ProductionOrderStatus.Produced);

        if (query.KitchenId is { } kitchenId)
        {
            orders = orders.Where(o => o.KitchenId == kitchenId);
        }

        if (query.FromDate is { } fromDate)
        {
            orders = orders.Where(o => o.ProductionDate >= fromDate);
        }

        if (query.ToDate is { } toDate)
        {
            orders = orders.Where(o => o.ProductionDate <= toDate);
        }

        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Join(orders, b => b.ProductionOrderId, o => o.Id, (b, o) => new { b.Id, b.SponsorSupplierId, b.ProducedQty })
            .ToListAsync(ct);

        Guid[] batchIds = [.. batches.Select(b => b.Id)];
        var moves = await db.MealTransactions.ApplyKitchenScope(db, kitchenContext)
            .Where(t => batchIds.Contains(t.MealBatchId)
                && (t.TransactionType == MealTransactionType.Distributed || t.TransactionType == MealTransactionType.Wasted))
            .GroupBy(t => new { t.MealBatchId, t.TransactionType })
            .Select(g => new { g.Key.MealBatchId, g.Key.TransactionType, Qty = g.Sum(t => t.Quantity) })
            .ToListAsync(ct);

        Dictionary<Guid, string> names = await Sponsors.NamesAsync(suppliers, batches.Select(b => b.SponsorSupplierId), ct);

        List<MealsBySponsorReportRow> rows = [.. batches
            .GroupBy(b => b.SponsorSupplierId)
            .Select(g =>
            {
                HashSet<Guid> ids = [.. g.Select(b => b.Id)];
                decimal Moved(MealTransactionType type) =>
                    -moves.Where(m => ids.Contains(m.MealBatchId) && m.TransactionType == type).Sum(m => m.Qty);
                return new MealsBySponsorReportRow(
                    g.Key, Sponsors.Name(names, g.Key) ?? NoSponsorAr, g.Count(), g.Sum(b => b.ProducedQty),
                    Moved(MealTransactionType.Distributed), Moved(MealTransactionType.Wasted));
            })
            .OrderBy(r => r.SponsorSupplierId is null)
            .ThenBy(r => r.SponsorNameAr, StringComparer.Ordinal)
            .ThenBy(r => r.SponsorSupplierId)];

        return Result.Success(new MealsBySponsorReportPage(
            [.. rows.Skip(query.Page * query.PageSize).Take(query.PageSize)], rows.Count));
    }
}
