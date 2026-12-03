using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Planning;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Contracts.Reports;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

/// <summary>
/// KV2-K10 (R2 / RP-10 + RP-15): the season report - planning (targets, achievement, missed by reason), production, meals out,
/// the materials reconciliation and the sponsors. One builder: the live read, the close freeze and the stale rebuild all use it.
/// The stored snapshot holds every figure (money included); <see cref="Redact"/> hides money on read for a caller without
/// Kitchen.Costing.View (FIX-2 D2: redaction on read, never in a stored snapshot).
/// </summary>
internal sealed class SeasonReportBuilder(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ISupplierDirectory suppliers)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<SeasonReport?> BuildAsync(Guid seasonId, CancellationToken ct)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(s => s.Id == seasonId, ct);
        if (season is null)
        {
            return null;
        }

        string? kitchenName = await db.Kitchens.AsNoTracking().Where(k => k.Id == season.KitchenId).Select(k => k.NameAr).FirstOrDefaultAsync(ct);
        IReadOnlyList<MealPlanRow> mealPlans = await new PlanningReader(db, kitchenContext)
            .MealPlansAsync(db.SeasonMealPlans.ApplyKitchenScope(kitchenContext).Where(m => m.SeasonId == season.Id), ct);
        List<MealPlanSummary> plans = [.. mealPlans.Select(r => r.MealPlan).OrderBy(m => m.MealNameAr, StringComparer.Ordinal).ThenBy(m => m.Id)];
        List<MissedByReason> missed = [.. plans.SelectMany(p => p.Figures.MissedByReason).GroupBy(m => m.Reason)
            .Select(g => new MissedByReason(g.Key, g.Sum(m => m.Missed))).OrderBy(m => m.Reason, StringComparer.Ordinal)];

        List<ProductionLine> lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => l.SeasonId == season.Id && (l.Status != ProductionLineStatus.Cancelled || l.RunCount > 0)).ToListAsync(ct);
        List<Guid> lineIds = [.. lines.Select(l => l.Id)];
        Dictionary<Guid, LineMoney> money = await LineMoneyReader.ReadAsync(db, lineIds, ct);
        decimal cost = money.Values.Sum(m => m.Actual);
        int produced = lines.Sum(l => l.ProducedServings);
        int runs = await db.ProductionRuns.ApplyKitchenScope(kitchenContext).CountAsync(r => r.SeasonId == season.Id, ct);

        // V5: the transit loss of the season's line transfers, at the dispatch rate.
        List<Guid> transfers = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .Where(r => r.SeasonId == season.Id && r.TransferDocumentId != null).Select(r => r.TransferDocumentId!.Value).Distinct().ToListAsync(ct);
        decimal transitLoss = (await stock.GetDocumentsAsync(transfers, ct)).SelectMany(d => d.Lines).Select(Production.TransferLines.Item).Sum(i => i.TransitLossValue ?? 0);

        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(b => b.SeasonId == season.Id)
            .Select(b => new { b.ProducedQty, b.RemainingQty }).ToListAsync(ct);
        var waste = await db.MealWaste.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(w => w.SeasonId == season.Id)
            .GroupBy(w => w.Reason).Select(g => new { Reason = g.Key, Qty = g.Sum(w => w.Quantity) }).ToListAsync(ct);
        int wasted = waste.Sum(w => w.Qty);
        int remaining = batches.Sum(b => b.RemainingQty);
        int mealsProduced = batches.Sum(b => b.ProducedQty);

        List<LineItemBalance> balances = await LineMaterials.BalancesAsync(db, lineIds, ct);
        Dictionary<Guid, decimal> consumedValues = await db.LineMaterialMovements.AsNoTracking().Where(m => lineIds.Contains(m.LineId) && m.Kind == LineMaterialKind.Consumed)
            .GroupBy(m => m.ItemId).Select(g => new { ItemId = g.Key, Value = g.Sum(m => m.Value) }).ToDictionaryAsync(x => x.ItemId, x => x.Value, ct);
        var items = (await stock.GetItemsAsync([.. balances.Select(b => b.ItemId).Distinct()], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        List<SeasonReportMaterial> materials = [.. balances.GroupBy(b => b.ItemId).Select(g =>
        {
            decimal received = g.Sum(b => b.Received - b.ReceiptCancelled);
            decimal fromShared = g.Sum(b => b.FromShared);
            decimal returned = g.Sum(b => b.Returned);
            return new SeasonReportMaterial(
                g.Key, items.GetValueOrDefault(g.Key), received, fromShared, returned, received + fromShared - returned, g.Sum(b => b.Consumed), g.Sum(b => b.Wasted),
                g.Sum(b => b.Released), g.Sum(b => b.Retained), decimal.Round(consumedValues.GetValueOrDefault(g.Key), 2));
        }).OrderBy(m => m.ItemNameAr, StringComparer.Ordinal).ThenBy(m => m.ItemId)];

        List<SeasonSponsor> sponsorRows = await db.SeasonSponsors.AsNoTracking().Where(s => s.SeasonId == season.Id)
            .OrderBy(s => s.Role).ThenBy(s => s.CreatedAtUtc).ThenBy(s => s.Id).ToListAsync(ct);
        Dictionary<Guid, string> sponsorNames = await Sponsors.NamesAsync(suppliers, sponsorRows.Select(r => (Guid?)r.SupplierId), ct);

        return new SeasonReport(
            season.Id, season.Code, season.NameAr, season.KitchenId, kitchenName, season.Status.ToString(), season.StartDate, season.EndDate, season.ClosedAtUtc,
            season.CarryOverToSeasonId, PlanTotals.Of([.. plans.Select(p => p.Figures)]), plans, missed,
            new SeasonReportProduction(
                lines.Count, runs, lines.Where(l => l.Status != ProductionLineStatus.Cancelled).Sum(l => l.PlannedServings), produced, decimal.Round(cost, 2),
                LineMoneyReader.PerServing(cost, produced), decimal.Round(money.Values.Sum(m => m.Waste), 2), decimal.Round(transitLoss, 2),
                decimal.Round(money.Values.Sum(m => m.Materials), 2), decimal.Round(money.Values.Sum(m => m.Other), 2)),
            new SeasonReportMeals(mealsProduced, mealsProduced - remaining - wasted, wasted, remaining, waste.Where(w => w.Reason == MealWasteReason.Expired).Sum(w => w.Qty)),
            materials,
            [.. sponsorRows.Select(r => new SeasonSponsorItem(
                r.Id, r.SeasonId, r.SupplierId, sponsorNames.GetValueOrDefault(r.SupplierId), r.Role.ToString(), r.ContributionAr, r.PledgedAmount, r.Notes, r.IsActive))],
            false, null, false);
    }

    /// <summary>SE-5: writes the frozen copy in the close transaction (after the D7 final evaluation). One Summary row per close.</summary>
    public async Task FreezeAsync(Guid seasonId, DateTime nowUtc, CancellationToken ct)
    {
        SeasonReport? report = await BuildAsync(seasonId, ct);
        if (report is null)
        {
            return;
        }

        db.SeasonReportSnapshots.Add(SeasonReportSnapshot.Write(
            seasonId, SeasonReportSnapshot.SummarySection, null, JsonSerializer.Serialize(report with { Frozen = true, FrozenAtUtc = nowUtc }, Json), nowUtc));
        await db.SaveChangesAsync(ct);
    }

    public static SeasonReport? Deserialize(string json) => JsonSerializer.Deserialize<SeasonReport>(json, Json);

    public static SeasonReport Redact(SeasonReport r, bool cost) => cost ? r : r with
    {
        Production = r.Production with { Cost = null, CostPerServing = null, WasteCost = null, TransitLossValue = null, MaterialsCost = null, OtherCost = null },
        Materials = [.. r.Materials.Select(m => m with { ConsumedValue = null })],
        Sponsors = [.. r.Sponsors.Select(s => s with { PledgedAmount = null })],
    };
}

/// <summary>R2: a Closed season answers its frozen copy (unless a D8 delete marked it stale - then live, <c>Stale = true</c>); any
/// other season is built live.</summary>
internal sealed class GetSeasonReportHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ISupplierDirectory suppliers, ICurrentUser currentUser)
    : IQueryHandler<GetSeasonReportQuery, SeasonReport>
{
    public async Task<Result<SeasonReport>> HandleAsync(GetSeasonReportQuery query, CancellationToken ct = default)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(s => s.Id == query.SeasonId, ct);
        if (season is null)
        {
            return SeasonErrors.NotFound;
        }

        bool cost = currentUser.HasPermission(KitchenPermissions.Costing.View);
        var snapshot = await db.SeasonReportSnapshots.AsNoTracking()
            .Where(s => s.SeasonId == season.Id && s.Section == SeasonReportSnapshot.SummarySection)
            .OrderByDescending(s => s.CreatedAtUtc).ThenByDescending(s => s.Id).Select(s => new { s.PayloadJson, s.IsStale }).FirstOrDefaultAsync(ct);
        if (season.Status == SeasonStatus.Closed && snapshot is { IsStale: false } && SeasonReportBuilder.Deserialize(snapshot.PayloadJson) is { } frozen)
        {
            return SeasonReportBuilder.Redact(frozen, cost);
        }

        SeasonReport live = (await new SeasonReportBuilder(db, kitchenContext, stock, suppliers).BuildAsync(season.Id, ct))!;
        return SeasonReportBuilder.Redact(live with { Stale = snapshot is { IsStale: true } }, cost);
    }
}

/// <summary>The kitchen dashboard (Kitchen.Dashboard.View): one kitchen, or every kitchen in the caller's scope. The season figures are
/// the Active seasons'.</summary>
internal sealed class GetKitchenDashboardHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenDashboardQuery, KitchenDashboard>
{
    public async Task<Result<KitchenDashboard>> HandleAsync(GetKitchenDashboardQuery query, CancellationToken ct = default) =>
        await KitchenDashboardBuilder.BuildAsync(
            db, kitchenContext, currentUser.HasPermission(KitchenPermissions.Costing.View), query.KitchenId,
            OrganizationCalendar.Today(timeProvider), timeProvider.GetUtcNow().UtcDateTime, ct);
}

/// <summary>KH: the dashboard's figures in one place - the dashboard route and the kitchen home (<c>GET /api/kitchen/home</c>) both
/// read them here. <paramref name="today"/> is the day the "today" figures are for (the home's <c>date</c>); <paramref name="now"/>
/// decides which meal batches are still in date. The "today" sums are bounded to that one Cairo day.</summary>
internal static class KitchenDashboardBuilder
{
    public static async Task<KitchenDashboard> BuildAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, bool cost, Guid? kitchen, DateOnly today, DateTime now, CancellationToken ct)
    {
        DateTime dayStart = OrganizationCalendar.LocalDayStartUtc(today);
        DateTime dayEnd = OrganizationCalendar.LocalDayStartUtc(today.AddDays(1));

        List<Guid> seasons = await db.Seasons.ApplyKitchenScope(kitchenContext)
            .Where(s => s.Status == SeasonStatus.Active && (kitchen == null || s.KitchenId == kitchen)).Select(s => s.Id).ToListAsync(ct);
        IQueryable<ProductionLine> lines = db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => kitchen == null || l.KitchenId == kitchen);
        var byStatus = await lines.Where(l => seasons.Contains(l.SeasonId)).GroupBy(l => l.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Planned = g.Sum(l => l.PlannedServings), Produced = g.Sum(l => l.ProducedServings) }).ToListAsync(ct);
        int producedToday = await db.ProductionRuns.ApplyKitchenScope(kitchenContext)
            .Where(r => (kitchen == null || r.KitchenId == kitchen) && r.EndAtUtc >= dayStart && r.EndAtUtc < dayEnd).SumAsync(r => (int?)r.Servings, ct) ?? 0;
        int missed = await db.OperationalPlans.ApplyKitchenScope(kitchenContext)
            .Where(p => seasons.Contains(p.SeasonId) && (kitchen == null || p.KitchenId == kitchen)).SumAsync(p => p.MissedQty, ct) ?? 0;
        int plansEnding = await db.OperationalPlans.ApplyKitchenScope(kitchenContext)
            .CountAsync(p => (kitchen == null || p.KitchenId == kitchen) && seasons.Contains(p.SeasonId) && (p.Status == OperationalPlanStatus.Approved || p.Status == OperationalPlanStatus.InProgress)
                && p.ToDate >= today && p.ToDate <= today.AddDays(3), ct);
        var onHand = await db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.RemainingQty > 0 && (kitchen == null || b.KitchenId == kitchen))
            .Select(b => new { b.RemainingQty, b.UseByUtc }).ToListAsync(ct);
        int openRequests = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .CountAsync(r => (kitchen == null || r.KitchenId == kitchen)
                && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled), ct);
        int transfersToReceive = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .CountAsync(r => (kitchen == null || r.KitchenId == kitchen) && r.TransferDocumentId != null
                && (r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled), ct);
        int openDistributions = await db.MealDistributions.ApplyKitchenScope(kitchenContext)
            .CountAsync(d => (kitchen == null || d.KitchenId == kitchen) && d.Status != MealDistributionStatus.Delivered && d.Status != MealDistributionStatus.Cancelled, ct);
        int pendingExtras = await db.ProductionExtras.ApplyKitchenScope(kitchenContext)
            .CountAsync(e => (kitchen == null || e.KitchenId == kitchen) && e.Status == ExtraStatus.PendingApproval, ct);

        int plannedToday = await lines.Where(l => l.PlannedDate == today && l.Status != ProductionLineStatus.Cancelled)
            .SumAsync(l => (int?)l.PlannedServings, ct) ?? 0;
        decimal distributedToday = -(await db.MealTransactions.ApplyKitchenScope(db, kitchenContext)
            .Where(t => t.TransactionType == MealTransactionType.Distributed && t.TransactionDate >= dayStart && t.TransactionDate < dayEnd
                && (kitchen == null || db.MealBatches.Any(b => b.Id == t.MealBatchId && b.KitchenId == kitchen)))
            .SumAsync(t => (decimal?)t.Quantity, ct) ?? 0);

        List<Guid> seasonLineIds = await lines.Where(l => seasons.Contains(l.SeasonId)).Select(l => l.Id).ToListAsync(ct);
        decimal? seasonCost = null;
        int seasonProduced = byStatus.Sum(s => s.Produced);
        if (cost)
        {
            seasonCost = await db.ProductionRuns.AsNoTracking().Where(r => seasonLineIds.Contains(r.LineId)).SumAsync(r => (decimal?)r.Cost, ct) ?? 0;
        }

        return new KitchenDashboard(
            kitchen, seasons.Count, [.. byStatus.OrderBy(s => s.Status).Select(s => new KitchenDashboardLineCount(s.Status.ToString(), s.Count))], producedToday,
            seasonProduced, byStatus.Where(s => s.Status != ProductionLineStatus.Cancelled).Sum(s => s.Planned), missed,
            onHand.Where(b => b.UseByUtc > now).Sum(b => b.RemainingQty), onHand.Count(b => b.UseByUtc > now && b.UseByUtc <= now.AddHours(24)),
            onHand.Where(b => b.UseByUtc <= now).Sum(b => b.RemainingQty), openRequests, transfersToReceive, openDistributions, pendingExtras, plansEnding,
            seasonCost is { } c ? decimal.Round(c, 2) : null, seasonCost is { } sc ? LineMoneyReader.PerServing(sc, seasonProduced) : null,
            plannedToday, (int)Math.Max(0, distributedToday));
    }
}
