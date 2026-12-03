using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Messaging;
using BuildingBlocks.Web.Csv;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Home;

/// <summary>KH: <c>GET /api/kitchen/decisions?kitchenId</c> - what needs the caller's decision. Each kind is read only when the caller
/// holds the permission that acts on it (a kind they can't act on is never read). At most 20 rows, most severe first, then the oldest;
/// <see cref="KitchenDecisions.Total"/> counts every row. A named kitchen must be in scope (404).</summary>
internal sealed class GetKitchenDecisionsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider time, IKitchenStockPosting stock,
    IKitchenFundReader funds, IKitchenExtraSettingsReader settings, IPurchaseOrderDirectory purchaseOrders, IProductDirectory products)
    : IQueryHandler<GetKitchenDecisionsQuery, KitchenDecisions>
{
    private const int MaxRows = 20;
    private const int ExpiringHours = 24;
    private const int MissingDaysAhead = 3;
    private const int FinanceWaitDays = 2;

    public async Task<Result<KitchenDecisions>> HandleAsync(GetKitchenDecisionsQuery query, CancellationToken ct = default)
    {
        Guid? kitchen = query.KitchenId;
        if (kitchen is { } named)
        {
            Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, named, ct);
            if (scope.IsFailure)
            {
                return scope.Error;
            }
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(time);
        List<Row> rows = [];

        if (currentUser.HasPermission(KitchenPermissions.MealDistributions.Confirm) || currentUser.HasPermission(KitchenPermissions.MealWaste.Create))
        {
            rows.AddRange(await MealsExpiringAsync(kitchen, now, ct));
        }

        if (currentUser.HasPermission(KitchenPermissions.MaterialRequests.Submit))
        {
            rows.AddRange(await LinesMissingAsync(kitchen, today, ct));
        }

        bool viewPos = currentUser.HasPermission(KitchenPermissions.Production.View);
        bool receivePos = currentUser.HasPermission(KitchenPermissions.Purchases.Receive);
        if (viewPos || receivePos)
        {
            rows.AddRange(await PurchaseOrdersAsync(kitchen, now, viewPos, receivePos, ct));
        }

        if (currentUser.HasPermission(KitchenPermissions.Deliveries.Receive))
        {
            rows.AddRange(await TransfersAsync(kitchen, ct));
        }

        if (currentUser.HasPermission(KitchenPermissions.Extras.Approve))
        {
            rows.AddRange(await ExtrasAsync(kitchen, ct));
        }

        if (kitchen is { } k && currentUser.HasPermission(KitchenPermissions.Costing.View))
        {
            rows.AddRange(await FundLowAsync(k, today, ct));
        }

        if (currentUser.HasPermission(KitchenPermissions.Production.Produce))
        {
            rows.AddRange(await LinesToFinishAsync(kitchen, now, ct));
        }

        if (currentUser.HasPermission(KitchenPermissions.Seasons.Manage))
        {
            rows.AddRange(await SeasonsEndedAsync(kitchen, today, ct));
        }

        List<KitchenDecision> items = [.. rows.OrderBy(r => HomeInsights.Rank(r.Decision.Severity)).ThenBy(r => r.Since).ThenBy(r => r.Decision.Key, StringComparer.Ordinal)
            .Take(MaxRows).Select(r => r.Decision)];
        return new KitchenDecisions(rows.Count, items);
    }

    private sealed record Row(KitchenDecision Decision, DateTime Since);

    private static string F(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

    private static string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Meal batches still in date that expire within 24 hours (Danger within 6).</summary>
    private async Task<IEnumerable<Row>> MealsExpiringAsync(Guid? kitchen, DateTime now, CancellationToken ct)
    {
        DateTime until = now.AddHours(ExpiringHours);
        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(b => (kitchen == null || b.KitchenId == kitchen) && b.RemainingQty > 0 && b.UseByUtc > now && b.UseByUtc <= until)
            .Join(db.Meals, b => b.MealId, m => m.Id, (b, m) => new { b.Id, b.Number, b.KitchenId, b.RemainingQty, b.ProducedQty, b.UseByUtc, b.ProducedAtUtc, Meal = m.NameAr })
            .ToListAsync(ct);
        return batches.Select(b =>
        {
            int hours = (int)Math.Ceiling((b.UseByUtc - now).TotalHours);
            return new Row(new KitchenDecision(
                "MealsExpiring", hours <= 6 ? "Danger" : "Warning", KitchenLabels.DecisionMealsExpiringTitle,
                F(KitchenLabels.DecisionMealsExpiringDetail, N(b.RemainingQty), b.Meal, b.Number, F(KitchenLabels.DecisionWithinHours, hours)),
                $"MealsExpiring:{b.Id}:{N(b.RemainingQty)}", b.KitchenId, b.Id, b.Number, ["distribute", "waste"]), b.ProducedAtUtc);
        });
    }

    /// <summary>Lines waiting for materials, planned within 3 days, with no live material request (nothing asked for yet).
    /// Danger when the planned day has come.</summary>
    private async Task<IEnumerable<Row>> LinesMissingAsync(Guid? kitchen, DateOnly today, CancellationToken ct)
    {
        DateOnly until = today.AddDays(MissingDaysAhead);
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => (kitchen == null || l.KitchenId == kitchen) && l.Status == ProductionLineStatus.AwaitingMaterials && l.PlannedDate <= until
                && !db.MaterialRequests.Any(r => r.LineId == l.Id
                    && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled)))
            .Join(db.Meals, l => l.MealId, m => m.Id, (l, m) => new { l.Id, l.Number, l.NameAr, l.KitchenId, l.PlannedDate, l.ApprovedAtUtc, l.CreatedAtUtc, Meal = m.NameAr })
            .ToListAsync(ct);
        return lines.Select(l => new Row(new KitchenDecision(
            "LineMissingMaterials", l.PlannedDate <= today ? "Danger" : "Warning", KitchenLabels.DecisionLineMissingTitle,
            F(KitchenLabels.DecisionLineMissingDetail, l.NameAr ?? l.Meal, l.Meal, ArabicFormat.Date(l.PlannedDate)),
            $"LineMissingMaterials:{l.Id}:{l.PlannedDate:yyyyMMdd}", l.KitchenId, l.Id, l.Number, ["buy", "openLine"]), l.ApprovedAtUtc ?? l.CreatedAtUtc));
    }

    /// <summary>The kitchen's open purchase orders (into its store or raised by it, however made): a Draft waits for finance (shown to readers of
    /// production, Warning after 2 days), a Sent / PartiallyReceived one waits to be received (shown to who receives).</summary>
    private async Task<IEnumerable<Row>> PurchaseOrdersAsync(Guid? kitchen, DateTime now, bool view, bool receive, CancellationToken ct)
    {
        IReadOnlyList<KitchenOpenPurchaseOrder> open = await purchaseOrders.ListOpenForKitchensAsync(kitchen is { } k ? [k] : null, ct);
        List<Row> rows = [];
        foreach ((Guid kitchenId, PurchaseOrderRef po) in open)
        {
            DateTime created = po.CreatedAtUtc ?? now;
            if (view && po.Status is "Draft" or "KitchenApproved")
            {
                int days = Math.Max(0, (int)(now - created).TotalDays);
                rows.Add(new Row(new KitchenDecision(
                    "PoAwaitingFinance", days >= FinanceWaitDays ? "Warning" : "Info", KitchenLabels.DecisionPoFinanceTitle,
                    F(KitchenLabels.DecisionPoFinanceDetail, po.Number, days), $"PoAwaitingFinance:{po.Id}:{po.Status}", kitchenId, po.Id, po.Number,
                    ["openPurchaseOrder"]), created));
            }
            else if (receive && po.Status is "Sent" or "PartiallyReceived")
            {
                DateTime sent = po.SentAtUtc ?? created;
                rows.Add(new Row(new KitchenDecision(
                    "PoReadyToReceive", "Info", KitchenLabels.DecisionPoReceiveTitle,
                    F(KitchenLabels.DecisionPoReceiveDetail, po.Number, ArabicFormat.Date(OrganizationCalendar.ToLocalDate(sent))),
                    $"PoReadyToReceive:{po.Id}:{po.Status}", kitchenId, po.Id, po.Number, ["receive", "openPurchaseOrder"]), sent));
            }
        }

        return rows;
    }

    /// <summary>Material requests with a transfer the kitchen store hasn't received (the dashboard's "transfers to receive").</summary>
    private async Task<IEnumerable<Row>> TransfersAsync(Guid? kitchen, CancellationToken ct)
    {
        var requests = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(r => (kitchen == null || r.KitchenId == kitchen) && r.TransferDocumentId != null
                && (r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled))
            .Select(r => new { r.Id, r.Number, r.KitchenId, r.TransferDocumentId, r.TransferDocumentNumber, r.SubmittedAtUtc, r.CreatedAtUtc })
            .ToListAsync(ct);
        return requests.Select(r => new Row(new KitchenDecision(
            "TransferToReceive", "Info", KitchenLabels.DecisionTransferTitle, F(KitchenLabels.DecisionTransferDetail, r.Number),
            $"TransferToReceive:{r.TransferDocumentId}", r.KitchenId, r.TransferDocumentId, r.TransferDocumentNumber, ["openTransfer"]),
            r.SubmittedAtUtc ?? r.CreatedAtUtc));
    }

    /// <summary>Extras waiting for approval that the caller may approve - never their own (C1, approval scope).</summary>
    private async Task<IEnumerable<Row>> ExtrasAsync(Guid? kitchen, CancellationToken ct)
    {
        Guid me = Guid.TryParse(currentUser.UserId, out Guid id) ? id : Guid.Empty;
        var extras = await db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser).AsNoTracking()
            .Where(e => (kitchen == null || e.KitchenId == kitchen) && e.Status == ExtraStatus.PendingApproval && e.RequestedByEmployeeId != me)
            .Join(db.ProductionLines, e => e.ProductionLineId, l => l.Id, (e, l) => new { e.Id, e.Number, e.KitchenId, e.ProductId, e.Quantity, e.CreatedAtUtc, Line = l.Number, LineName = l.NameAr })
            .ToListAsync(ct);
        if (extras.Count == 0)
        {
            return [];
        }

        var names = (await products.GetAsync([.. extras.Select(e => e.ProductId).Distinct()], ct)).ToDictionary(p => p.Id, p => p.NameAr);
        return extras.Select(e => new Row(new KitchenDecision(
            "ExtraPending", "Warning", KitchenLabels.DecisionExtraTitle,
            F(KitchenLabels.DecisionExtraDetail, e.Number, e.LineName ?? e.Line, $"{N(e.Quantity)} {names.GetValueOrDefault(e.ProductId, "—")}"),
            $"ExtraPending:{e.Id}", e.KitchenId, e.Id, e.Number, ["approve", "reject"]), e.CreatedAtUtc));
    }

    /// <summary>The home's fund rule (B9): low = balance ≤ 0, or fewer days of cover than <c>Kitchen.FundWarnDays</c>.</summary>
    private async Task<IEnumerable<Row>> FundLowAsync(Guid kitchen, DateOnly today, CancellationToken ct)
    {
        KitchenHomeSettings config = await settings.GetHomeAsync(ct);
        var season = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(s => s.KitchenId == kitchen && s.Status == SeasonStatus.Active).Select(s => new { s.Id, s.StartDate }).FirstOrDefaultAsync(ct);
        KitchenHomeFund? fund = await GetKitchenHomeHandler.FundAsync(db, stock, funds, kitchen, season?.Id, season?.StartDate, today, config.FundWarnDays, ct);
        if (fund is not { Low: true })
        {
            return [];
        }

        return [new Row(new KitchenDecision(
            "FundLow", fund.Balance <= 0 ? "Danger" : "Warning", KitchenLabels.DecisionFundLowTitle,
            FundDetail(fund),
            $"FundLow:{fund.FundId}:{(fund.Balance <= 0 ? "empty" : "low")}", kitchen, fund.FundId, null, ["openFund"]), DateTime.MinValue)];
    }

    /// <summary>KH-FIX: no "0 days" when nothing was spent yet - an empty fund says it can't pay, an unspent one says so.</summary>
    private static string FundDetail(KitchenHomeFund fund) =>
        fund.Balance <= 0 ? F(KitchenLabels.DecisionFundEmptyDetail, N(fund.Balance))
        : fund.DaysOfCover is { } d ? F(KitchenLabels.DecisionFundLowDetail, N(fund.Balance), N(d))
        : F(KitchenLabels.DecisionFundNoSpendDetail, N(fund.Balance));

    /// <summary>KH-FIX: an Active season whose end date has passed - closing it is the owner's decision, so the home only
    /// says so (Warning; Danger after 14 days).</summary>
    private async Task<IEnumerable<Row>> SeasonsEndedAsync(Guid? kitchen, DateOnly today, CancellationToken ct)
    {
        var seasons = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(s => (kitchen == null || s.KitchenId == kitchen) && s.Status == SeasonStatus.Active && s.EndDate < today)
            .Select(s => new { s.Id, s.Code, s.NameAr, s.KitchenId, s.EndDate })
            .ToListAsync(ct);
        return seasons.Select(s => new Row(new KitchenDecision(
            "SeasonEnded", today.DayNumber - s.EndDate.DayNumber > 14 ? "Danger" : "Warning", KitchenLabels.DecisionSeasonEndedTitle,
            F(KitchenLabels.DecisionSeasonEndedDetail, s.NameAr, CsvFormat.Date(s.EndDate)),
            $"SeasonEnded:{s.Id}", s.KitchenId, s.Id, s.Code, ["openSeason"]), s.EndDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)));
    }

    /// <summary>Lines in production for more than 2 hours - did the cooking finish? Warning after a day.</summary>
    private async Task<IEnumerable<Row>> LinesToFinishAsync(Guid? kitchen, DateTime now, CancellationToken ct)
    {
        DateTime before = now.AddHours(-2);
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => (kitchen == null || l.KitchenId == kitchen) && l.Status == ProductionLineStatus.InProduction && l.FirstRunAtUtc != null && l.FirstRunAtUtc <= before)
            .Join(db.Meals, l => l.MealId, m => m.Id, (l, m) => new { l.Id, l.Number, l.NameAr, l.KitchenId, Started = l.FirstRunAtUtc!.Value, Meal = m.NameAr })
            .ToListAsync(ct);
        return lines.Select(l => new Row(new KitchenDecision(
            "LineToFinish", now - l.Started >= TimeSpan.FromDays(1) ? "Warning" : "Info", KitchenLabels.DecisionLineFinishTitle,
            F(KitchenLabels.DecisionLineFinishDetail, l.NameAr ?? l.Meal, l.Meal, ArabicFormat.Instant(l.Started)),
            $"LineToFinish:{l.Id}", l.KitchenId, l.Id, l.Number, ["finish", "openLine"]), l.Started));
    }
}
