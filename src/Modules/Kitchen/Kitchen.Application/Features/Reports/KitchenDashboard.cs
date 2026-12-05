using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

/// <summary>The kitchen dashboard (Kitchen.Dashboard.View): every production line, no warehouse filter (KL). The period figures
/// are the last 30 days.</summary>
internal sealed class GetKitchenDashboardHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenDashboardQuery, KitchenDashboard>
{
    public async Task<Result<KitchenDashboard>> HandleAsync(GetKitchenDashboardQuery query, CancellationToken ct = default) =>
        await KitchenDashboardBuilder.BuildAsync(
            db, kitchenContext, currentUser.HasPermission(KitchenPermissions.Costing.View),
            OrganizationCalendar.Today(timeProvider), timeProvider.GetUtcNow().UtcDateTime, ct);
}

/// <summary>The dashboard's figures. <paramref name="today"/> is the day the "today" figures are for; <paramref name="now"/> decides which
/// meal batches are still in date. Lines are counted by their display status (<see cref="LineStatusView"/>); the 30-day cost is the meal
/// cost of the batches produced in the period (materials + the line's other costs, <see cref="LineOtherCosts.BatchUnitCost"/>).</summary>
internal static class KitchenDashboardBuilder
{
    public const int PeriodDays = 30;

    public static async Task<KitchenDashboard> BuildAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, bool cost, DateOnly today, DateTime now, CancellationToken ct)
    {
        DateTime dayStart = OrganizationCalendar.LocalDayStartUtc(today);
        DateTime dayEnd = OrganizationCalendar.LocalDayStartUtc(today.AddDays(1));
        DateTime periodStart = OrganizationCalendar.LocalDayStartUtc(today.AddDays(1 - PeriodDays));

        IQueryable<ProductionLine> lines = db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking();

        var byStatus = await lines.GroupBy(l => l.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        List<KitchenDashboardLineCount> linesByStatus = [.. LineStatusView.Shown.Select(s => new KitchenDashboardLineCount(
            s.ToString(), byStatus.Where(x => LineStatusView.Display(x.Status) == s).Sum(x => x.Count)))];
        IQueryable<ProductionRun> runs = db.ProductionRuns.ApplyKitchenScope(kitchenContext).AsNoTracking();
        int producedToday = await runs.Where(r => r.EndAtUtc >= dayStart && r.EndAtUtc < dayEnd).SumAsync(r => (int?)r.Servings, ct) ?? 0;
        int producedPeriod = await runs.Where(r => r.EndAtUtc >= periodStart && r.EndAtUtc < dayEnd).SumAsync(r => (int?)r.Servings, ct) ?? 0;
        int plannedPeriod = await lines.Where(l => l.PlannedDate > today.AddDays(-PeriodDays) && l.PlannedDate <= today
            && l.Status != ProductionLineStatus.Cancelled).SumAsync(l => (int?)l.PlannedServings, ct) ?? 0;

        var onHand = await db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.RemainingQty > 0)
            .Select(b => new { b.RemainingQty, b.UseByUtc }).ToListAsync(ct);
        int openRequests = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).CountAsync(r =>
            r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled, ct);
        int openDistributions = await db.MealDistributions.ApplyKitchenScope(kitchenContext)
            .CountAsync(d => d.Status != MealDistributionStatus.Delivered && d.Status != MealDistributionStatus.Cancelled, ct);

        int plannedToday = await lines.Where(l => l.PlannedDate == today && l.Status != ProductionLineStatus.Cancelled)
            .SumAsync(l => (int?)l.PlannedServings, ct) ?? 0;
        decimal distributedToday = -(await db.MealTransactions.ApplyKitchenScope(db, kitchenContext)
            .Where(t => t.TransactionType == MealTransactionType.Distributed && t.TransactionDate >= dayStart && t.TransactionDate < dayEnd)
            .SumAsync(t => (decimal?)t.Quantity, ct) ?? 0);

        decimal? periodCost = null;
        decimal? perServing = null;
        if (cost)
        {
            var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
                .Where(b => b.ProducedAtUtc >= periodStart && b.ProducedAtUtc < dayEnd)
                .Select(b => new { b.ProducedQty, b.UnitCost, b.ProductionLineId }).ToListAsync(ct);
            Dictionary<Guid, decimal> other = await LineOtherCosts.PerProducedServingAsync(db, [.. batches.Select(b => b.ProductionLineId).Distinct()], ct);
            var costed = batches.Select(b => new { b.ProducedQty, Unit = LineOtherCosts.BatchUnitCost(b.UnitCost, other.GetValueOrDefault(b.ProductionLineId)) })
                .Where(b => b.Unit is not null).ToList();
            periodCost = decimal.Round(costed.Sum(b => b.Unit!.Value * b.ProducedQty), 2);
            int servings = costed.Sum(b => b.ProducedQty);
            perServing = servings > 0 ? decimal.Round(periodCost.Value / servings, 2) : null;
        }

        return new KitchenDashboard(
            linesByStatus, producedToday, producedPeriod, plannedPeriod,
            onHand.Where(b => b.UseByUtc > now).Sum(b => b.RemainingQty), onHand.Count(b => b.UseByUtc > now && b.UseByUtc <= now.AddHours(24)),
            onHand.Where(b => b.UseByUtc <= now).Sum(b => b.RemainingQty), openRequests, openDistributions,
            periodCost, perServing, plannedToday, (int)Math.Max(0, distributedToday));
    }

}
