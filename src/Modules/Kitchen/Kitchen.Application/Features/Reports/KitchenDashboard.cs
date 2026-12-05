using BuildingBlocks;
using BuildingBlocks.Messaging;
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

/// <summary>The kitchen dashboard (Kitchen.Dashboard.View): every production line, or the lines of one warehouse. The period figures
/// are the last 30 days (production without kitchens has no seasons).</summary>
internal sealed class GetKitchenDashboardHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenDashboardQuery, KitchenDashboard>
{
    public async Task<Result<KitchenDashboard>> HandleAsync(GetKitchenDashboardQuery query, CancellationToken ct = default) =>
        await KitchenDashboardBuilder.BuildAsync(
            db, kitchenContext, currentUser.HasPermission(KitchenPermissions.Costing.View), query.WarehouseId,
            OrganizationCalendar.Today(timeProvider), timeProvider.GetUtcNow().UtcDateTime, ct);
}

/// <summary>The dashboard's figures in one place - the dashboard route and the home (<c>GET /api/kitchen/home</c>) both read them here.
/// <paramref name="today"/> is the day the "today" figures are for; <paramref name="now"/> decides which meal batches are still in date.
/// A warehouse narrows to the lines produced in it (and their batches, requests, extras and distributions).</summary>
internal static class KitchenDashboardBuilder
{
    public const int PeriodDays = 30;

    public static async Task<KitchenDashboard> BuildAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, bool cost, Guid? warehouse, DateOnly today, DateTime now, CancellationToken ct)
    {
        DateTime dayStart = OrganizationCalendar.LocalDayStartUtc(today);
        DateTime dayEnd = OrganizationCalendar.LocalDayStartUtc(today.AddDays(1));
        DateTime periodStart = OrganizationCalendar.LocalDayStartUtc(today.AddDays(1 - PeriodDays));

        IQueryable<ProductionLine> lines = db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => warehouse == null || l.WarehouseId == warehouse);
        IQueryable<Guid> lineIds = lines.Select(l => l.Id);

        var byStatus = await lines.GroupBy(l => l.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        IQueryable<Domain.Lines.ProductionRun> runs = db.ProductionRuns.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(r => lineIds.Contains(r.LineId));
        int producedToday = await runs.Where(r => r.EndAtUtc >= dayStart && r.EndAtUtc < dayEnd).SumAsync(r => (int?)r.Servings, ct) ?? 0;
        int producedPeriod = await runs.Where(r => r.EndAtUtc >= periodStart && r.EndAtUtc < dayEnd).SumAsync(r => (int?)r.Servings, ct) ?? 0;
        int plannedPeriod = await lines.Where(l => l.PlannedDate > today.AddDays(-PeriodDays) && l.PlannedDate <= today
            && l.Status != ProductionLineStatus.Cancelled).SumAsync(l => (int?)l.PlannedServings, ct) ?? 0;

        var onHand = await db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.RemainingQty > 0 && lineIds.Contains(b.ProductionLineId))
            .Select(b => new { b.RemainingQty, b.UseByUtc }).ToListAsync(ct);
        IQueryable<Domain.Requests.MaterialRequest> requests = db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .Where(r => warehouse == null || r.LineId != null && lineIds.Contains(r.LineId.Value));
        int openRequests = await requests.CountAsync(r =>
            r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled, ct);
        int transfersToReceive = await requests.CountAsync(r => r.TransferDocumentId != null
            && (r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled), ct);
        int openDistributions = await db.MealDistributions.ApplyKitchenScope(kitchenContext)
            .CountAsync(d => d.Status != MealDistributionStatus.Delivered && d.Status != MealDistributionStatus.Cancelled
                && (warehouse == null || db.MealDistributionAllocations.Any(a => a.DistributionId == d.Id && lineIds.Contains(a.LineId))), ct);
        int pendingExtras = await db.ProductionExtras.ApplyKitchenScope(kitchenContext)
            .CountAsync(e => e.Status == ExtraStatus.PendingApproval && lineIds.Contains(e.ProductionLineId), ct);

        int plannedToday = await lines.Where(l => l.PlannedDate == today && l.Status != ProductionLineStatus.Cancelled)
            .SumAsync(l => (int?)l.PlannedServings, ct) ?? 0;
        decimal distributedToday = -(await db.MealTransactions.ApplyKitchenScope(db, kitchenContext)
            .Where(t => t.TransactionType == MealTransactionType.Distributed && t.TransactionDate >= dayStart && t.TransactionDate < dayEnd
                && db.MealBatches.Any(b => b.Id == t.MealBatchId && lineIds.Contains(b.ProductionLineId)))
            .SumAsync(t => (decimal?)t.Quantity, ct) ?? 0);

        decimal? periodCost = null;
        if (cost)
        {
            periodCost = await runs.Where(r => r.EndAtUtc >= periodStart && r.EndAtUtc < dayEnd).SumAsync(r => (decimal?)r.Cost, ct) ?? 0;
        }

        return new KitchenDashboard(
            warehouse, [.. byStatus.OrderBy(s => s.Status).Select(s => new KitchenDashboardLineCount(s.Status.ToString(), s.Count))], producedToday,
            producedPeriod, plannedPeriod,
            onHand.Where(b => b.UseByUtc > now).Sum(b => b.RemainingQty), onHand.Count(b => b.UseByUtc > now && b.UseByUtc <= now.AddHours(24)),
            onHand.Where(b => b.UseByUtc <= now).Sum(b => b.RemainingQty), openRequests, transfersToReceive, openDistributions, pendingExtras,
            periodCost is { } c ? decimal.Round(c, 2) : null, periodCost is { } pc ? LineMoneyReader.PerServing(pc, producedPeriod) : null,
            plannedToday, (int)Math.Max(0, distributedToday));
    }
}
