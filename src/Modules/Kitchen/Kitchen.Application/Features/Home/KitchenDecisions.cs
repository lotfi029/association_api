using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Home;

/// <summary>KH: <c>GET /api/kitchen/decisions</c> - what needs the caller's decision, over all production (KL-A4: no warehouse filter;
/// no transfer, extra or fund decisions). Each kind is read only when the caller holds the permission that acts on it. At most 20 rows,
/// most severe first, then the oldest; <see cref="KitchenDecisions.Total"/> counts every row.</summary>
internal sealed class GetKitchenDecisionsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time,
    IPurchaseOrderDirectory purchaseOrders)
    : IQueryHandler<GetKitchenDecisionsQuery, KitchenDecisions>
{
    private const int MaxRows = 20;
    private const int ExpiringHours = 24;
    private const int MissingDaysAhead = 3;
    private const int FinanceWaitDays = 2;

    public async Task<Result<KitchenDecisions>> HandleAsync(GetKitchenDecisionsQuery query, CancellationToken ct = default)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);
        List<Row> rows = [];

        if (currentUser.HasPermission(KitchenPermissions.MealDistributions.Confirm) || currentUser.HasPermission(KitchenPermissions.MealWaste.Create))
        {
            rows.AddRange(await MealsExpiringAsync(now, ct));
        }

        if (currentUser.HasPermission(KitchenPermissions.MaterialRequests.Submit))
        {
            rows.AddRange(await LinesMissingAsync(today, ct));
        }

        bool viewPos = currentUser.HasPermission(KitchenPermissions.Production.View);
        bool receivePos = currentUser.HasPermission(KitchenPermissions.Purchases.Receive);
        if (viewPos || receivePos)
        {
            rows.AddRange(await PurchaseOrdersAsync(now, viewPos, receivePos, ct));
        }

        if (currentUser.HasPermission(KitchenPermissions.Production.Produce))
        {
            rows.AddRange(await LinesToFinishAsync(now, ct));
            rows.AddRange(await LeftoversAsync(now, ct));
        }

        List<KitchenDecision> items = [.. rows.OrderBy(r => HomeInsights.Rank(r.Decision.Severity)).ThenBy(r => r.Since).ThenBy(r => r.Decision.Key, StringComparer.Ordinal)
            .Take(MaxRows).Select(r => r.Decision)];
        return new KitchenDecisions(rows.Count, items);
    }

    private sealed record Row(KitchenDecision Decision, DateTime Since);

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

    private static string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Meal batches still in date that expire within 24 hours (Danger within 6).</summary>
    private async Task<IEnumerable<Row>> MealsExpiringAsync(DateTime now, CancellationToken ct)
    {
        DateTime until = now.AddHours(ExpiringHours);
        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => b.RemainingQty > 0 && b.UseByUtc > now && b.UseByUtc <= until)
            .Join(db.Meals, b => b.MealId, m => m.Id, (b, m) => new { b.Id, b.Number, b.RemainingQty, b.ProducedQty, b.UseByUtc, b.ProducedAtUtc, Meal = m.NameAr })
            .ToListAsync(ct);
        return batches.Select(b =>
        {
            int hours = (int)Math.Ceiling((b.UseByUtc - now).TotalHours);
            return new Row(new KitchenDecision(
                "MealsExpiring", hours <= 6 ? "Danger" : "Warning", KitchenLabels.DecisionMealsExpiringTitle,
                F(KitchenLabels.DecisionMealsExpiringDetail, N(b.RemainingQty), b.Meal, b.Number, F(KitchenLabels.DecisionWithinHours, hours)),
                $"MealsExpiring:{b.Id}:{N(b.RemainingQty)}", b.Id, b.Number, ["distribute", "waste"]), b.ProducedAtUtc);
        });
    }

    /// <summary>Lines waiting for materials, planned within 3 days, with no live material request (nothing asked for yet).
    /// Danger when the planned day has come.</summary>
    private async Task<IEnumerable<Row>> LinesMissingAsync(DateOnly today, CancellationToken ct)
    {
        DateOnly until = today.AddDays(MissingDaysAhead);
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => l.Status == ProductionLineStatus.AwaitingMaterials && l.PlannedDate <= until
                && !db.MaterialRequests.Any(r => r.LineId == l.Id
                    && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled)))
            .Join(db.Meals, l => l.MealId, m => m.Id, (l, m) => new { l.Id, l.Number, l.NameAr, l.PlannedDate, l.ApprovedAtUtc, l.CreatedAtUtc, Meal = m.NameAr })
            .ToListAsync(ct);
        return lines.Select(l => new Row(new KitchenDecision(
            "LineMissingMaterials", l.PlannedDate <= today ? "Danger" : "Warning", KitchenLabels.DecisionLineMissingTitle,
            F(KitchenLabels.DecisionLineMissingDetail, l.NameAr ?? l.Meal, l.Meal, ArabicFormat.Date(l.PlannedDate)),
            $"LineMissingMaterials:{l.Id}:{l.PlannedDate:yyyyMMdd}", l.Id, l.Number, ["buy", "openLine"]), l.ApprovedAtUtc ?? l.CreatedAtUtc));
    }

    /// <summary>The kitchen's open purchase orders (into its store or raised by it, however made): a Draft sent for approval waits for finance (shown to readers of
    /// production, Warning after 2 days), an InProgress / PartiallyReceived one waits to be received (shown to who receives).</summary>
    private async Task<IEnumerable<Row>> PurchaseOrdersAsync(DateTime now, bool view, bool receive, CancellationToken ct)
    {
        IReadOnlyList<PurchaseOrderRef> open = await purchaseOrders.ListOpenForKitchenAsync(ct);
        List<Row> rows = [];
        foreach (PurchaseOrderRef po in open)
        {
            DateTime created = po.CreatedAtUtc ?? now;
            if (view && po.AwaitsFinance) // KL-A3 (Q4): a kitchen draft waits for finance only once the kitchen sent it
            {
                created = po.SentForApprovalAtUtc ?? created;
                int days = Math.Max(0, (int)(now - created).TotalDays);
                rows.Add(new Row(new KitchenDecision(
                    "PoAwaitingFinance", days >= FinanceWaitDays ? "Warning" : "Info", KitchenLabels.DecisionPoFinanceTitle,
                    F(KitchenLabels.DecisionPoFinanceDetail, po.Number, days), $"PoAwaitingFinance:{po.Id}:{po.Status}", po.Id, po.Number,
                    ["openPurchaseOrder"]), created));
            }
            else if (receive && po.Status is "InProgress" or "PartiallyReceived")
            {
                DateTime sent = po.SentAtUtc ?? created;
                rows.Add(new Row(new KitchenDecision(
                    "PoReadyToReceive", "Info", KitchenLabels.DecisionPoReceiveTitle,
                    F(KitchenLabels.DecisionPoReceiveDetail, po.Number, ArabicFormat.Date(OrganizationCalendar.ToLocalDate(sent))),
                    $"PoReadyToReceive:{po.Id}:{po.Status}", po.Id, po.Number, ["receive", "openPurchaseOrder"]), sent));
            }
        }

        return rows;
    }

    /// <summary>Lines in production for more than 2 hours - did the cooking finish? Warning after a day.</summary>
    private async Task<IEnumerable<Row>> LinesToFinishAsync(DateTime now, CancellationToken ct)
    {
        DateTime before = now.AddHours(-2);
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => l.Status == ProductionLineStatus.InProduction && l.FirstRunAtUtc != null && l.FirstRunAtUtc <= before)
            .Join(db.Meals, l => l.MealId, m => m.Id, (l, m) => new { l.Id, l.Number, l.NameAr, Started = l.FirstRunAtUtc!.Value, Meal = m.NameAr })
            .ToListAsync(ct);
        return lines.Select(l => new Row(new KitchenDecision(
            "LineToFinish", now - l.Started >= TimeSpan.FromDays(1) ? "Warning" : "Info", KitchenLabels.DecisionLineFinishTitle,
            F(KitchenLabels.DecisionLineFinishDetail, l.NameAr ?? l.Meal, l.Meal, ArabicFormat.Instant(l.Started)),
            $"LineToFinish:{l.Id}", l.Id, l.Number, ["finish", "openLine"]), l.Started));
    }

    /// <summary>KLF (H3): a closed line that still keeps materials - they stay with it until someone returns them by hand.</summary>
    private async Task<IEnumerable<Row>> LeftoversAsync(DateTime now, CancellationToken ct)
    {
        List<(Guid LineId, Guid ItemId, decimal Qty)> left = await LineLeftovers.ReadAsync(db, db.ProductionLines.ApplyKitchenScope(kitchenContext), ct);
        if (left.Count == 0)
        {
            return [];
        }

        List<Guid> ids = [.. left.Select(x => x.LineId).Distinct()];
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => ids.Contains(l.Id))
            .Join(db.Meals, l => l.MealId, m => m.Id, (l, m) => new { l.Id, l.Number, l.NameAr, Closed = l.ClosedAtUtc ?? l.LastRunAtUtc, Meal = m.NameAr })
            .ToListAsync(ct);
        ILookup<Guid, (Guid LineId, Guid ItemId, decimal Qty)> byLine = left.ToLookup(x => x.LineId);
        return lines.Select(l => new Row(new KitchenDecision(
            "LineLeftovers", "Info", KitchenLabels.DecisionLeftoversTitle,
            F(KitchenLabels.DecisionLeftoversDetail, l.NameAr ?? l.Meal, byLine[l.Id].Count()),
            $"LineLeftovers:{l.Id}:{string.Join(",", byLine[l.Id].OrderBy(x => x.ItemId).Select(x => N(x.Qty)))}", l.Id, l.Number,
            ["returnLeftover", "openLine"]), l.Closed ?? now));
    }
}
