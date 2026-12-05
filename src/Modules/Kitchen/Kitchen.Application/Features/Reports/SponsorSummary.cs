using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

/// <summary>KW2/AF-K1: the sponsor profile's kitchen part (replaces the KS-A2 order/meal summary). Fixed number of queries.
/// Lines and batches read through <c>ApplyKitchenScope</c>; season sponsors through the scoped seasons.</summary>
internal sealed class GetSponsorKitchenSummaryHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, ISupplierDirectory suppliers)
    : IQueryHandler<GetSponsorKitchenSummaryQuery, SponsorKitchenSummary>
{
    private const int LatestLines = 20;

    public async Task<Result<SponsorKitchenSummary>> HandleAsync(GetSponsorKitchenSummaryQuery query, CancellationToken cancellationToken = default)
    {
        Guid supplierId = query.SupplierId;
        if ((await suppliers.GetAsync([supplierId], cancellationToken)).Count == 0)
        {
            return ReportErrors.SupplierNotFound;
        }

        bool linesVisible = currentUser.HasPermission(KitchenPermissions.Production.View);

        SponsorKitchenTotals? totals = null;
        List<SponsorKitchenLine>? lines = null;
        if (linesVisible)
        {
            IQueryable<Domain.Lines.ProductionLine> sponsored = db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
                .Where(l => l.SponsorSupplierId == supplierId);
            var sums = await sponsored.GroupBy(_ => 1)
                .Select(g => new { Count = g.Count(), Planned = g.Sum(l => l.PlannedServings), Produced = g.Sum(l => l.ProducedServings) })
                .FirstOrDefaultAsync(cancellationToken);
            int distributed = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
                .Where(b => b.SponsorSupplierId == supplierId)
                .SumAsync(b => (int?)(b.ProducedQty - b.RemainingQty - b.InWarehouseQty - (db.MealWaste.Where(w => w.MealBatchId == b.Id).Sum(w => (int?)w.Quantity) ?? 0)),
                    cancellationToken) ?? 0; // MB-8: distributed = produced - remaining - wasted (RP-8's rule)
            var latest = await sponsored.OrderByDescending(l => l.PlannedDate).ThenByDescending(l => l.Number).Take(LatestLines)
                .Select(l => new { l.Id, l.Number, l.MealId, l.PlannedServings, l.ProducedServings, l.Status, l.PlannedDate })
                .ToListAsync(cancellationToken);
            Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, latest.Select(l => l.MealId), cancellationToken);
            totals = new SponsorKitchenTotals(sums?.Count ?? 0, sums?.Planned ?? 0, sums?.Produced ?? 0, distributed);
            lines = [.. latest.Select(l => new SponsorKitchenLine(l.Id, l.Number, l.MealId,
                meals.GetValueOrDefault(l.MealId), l.PlannedServings, l.ProducedServings, l.Status.ToString(), l.PlannedDate))];
        }

        SponsorMealsReceived? received = null;
        if (currentUser.HasPermission(KitchenPermissions.MealDistributions.View))
        {
            // MSP: every distribution with a line naming the sponsor; cancelled ones left out.
            var rows = await db.MealDistributions.AsNoTracking()
                .Where(d => d.Mode == MealDistributionMode.Sponsor && d.Status != MealDistributionStatus.Cancelled)
                .Join(db.MealDistributionLines.AsNoTracking().Where(l => l.SupplierId == supplierId), d => d.Id, l => l.DistributionId,
                    (d, l) => new { d.Id, d.Number, d.Status, d.PlannedDate, d.ActualDate, l.RequestedQty, l.DeliveredQty })
                .ToListAsync(cancellationToken);
            var byDistribution = rows.GroupBy(r => r.Id)
                .Select(g => new
                {
                    First = g.First(),
                    Servings = g.Sum(r => r.Status == MealDistributionStatus.Delivered ? r.DeliveredQty ?? 0 : r.RequestedQty),
                })
                .ToList();
            var latest = byDistribution.OrderByDescending(x => x.First.PlannedDate).ThenByDescending(x => x.First.Number).Take(LatestLines).ToList();
            received = new SponsorMealsReceived(
                byDistribution.Count,
                byDistribution.Where(x => x.First.Status == MealDistributionStatus.Delivered).Sum(x => x.Servings),
                byDistribution.Where(x => x.First.Status != MealDistributionStatus.Delivered).Sum(x => x.Servings),
                [.. latest.Select(x => new SponsorReceivedDistribution(x.First.Id, x.First.Number,
                    x.First.Status.ToString(), x.First.PlannedDate, x.First.ActualDate, x.Servings))]);
        }

        return new SponsorKitchenSummary(supplierId, totals, lines, received);
    }
}
