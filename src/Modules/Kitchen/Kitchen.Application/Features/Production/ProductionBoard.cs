using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>K-R0 (kitchen redesign, dashboard B): the production board of one day - every open line planned on or before the day,
/// plus the lines finished that day, each in its lane (Waiting / Ready / InProduction / Done), with the share of its open servings
/// its retained materials cover, and the meal batches that expire within 24 hours. Set-based: a fixed number of queries.</summary>
internal sealed class GetKitchenBoardHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time)
    : IQueryHandler<GetKitchenBoardQuery, KitchenBoard>
{
    public const string Waiting = "Waiting";
    public const string Ready = "Ready";
    public const string InProduction = "InProduction";
    public const string Done = "Done";

    public async Task<Result<KitchenBoard>> HandleAsync(GetKitchenBoardQuery query, CancellationToken ct = default)
    {
        DateOnly date = query.Date ?? OrganizationCalendar.Today(time);
        DateTime dayStart = OrganizationCalendar.LocalDayStartUtc(date);
        DateTime dayEnd = OrganizationCalendar.LocalDayStartUtc(date.AddDays(1));

        IQueryable<ProductionLine> scoped = db.ProductionLines.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } k)
        {
            scoped = scoped.Where(l => l.KitchenId == k);
        }

        IQueryable<Guid> open = scoped.Where(l => l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort
            && l.Status != ProductionLineStatus.Cancelled && l.PlannedDate <= date).Select(l => l.Id);
        IQueryable<Guid> done = scoped.Where(l => l.Status == ProductionLineStatus.Produced || l.Status == ProductionLineStatus.ClosedShort)
            .Where(l => (l.ClosedAtUtc ?? l.LastRunAtUtc) >= dayStart && (l.ClosedAtUtc ?? l.LastRunAtUtc) < dayEnd).Select(l => l.Id);
        IQueryable<ProductionLine> lines = scoped.Where(l => open.Contains(l.Id) || done.Contains(l.Id));

        List<ProductionLine> rows = await lines.AsNoTracking().Take(500).ToListAsync(ct);
        List<Guid> ids = [.. rows.Select(l => l.Id)];
        List<ProductionLineSummary> summaries = await ProductionReads.LinesAsync(db, kitchenContext, scoped.Where(l => ids.Contains(l.Id)), ct);
        var byId = summaries.ToDictionary(s => s.Id);

        // Coverage reads the ONE allocation (LineReadiness, SU-6) so the board agrees with the Ready status: what the line retains
        // plus the shared stock it is given, against what it still needs. One allocation per kitchen on the board.
        Dictionary<Guid, LineSupplyState> supply = [];
        foreach (Guid kitchenId in rows.Where(l => l.IsApproved).Select(l => l.KitchenId).Distinct())
        {
            if (await stock.GetStoreAsync(kitchenId, ct) is { } store)
            {
                foreach ((Guid lineId, LineSupplyState state) in await LineReadiness.AllocateAsync(db, stock, purchaseOrders, kitchenId, store.WarehouseId, null, null, ct))
                {
                    supply[lineId] = state;
                }
            }
        }

        bool money = CostVisibility.Visible(currentUser);
        List<KitchenBoardCard> cards = [];
        foreach (ProductionLine line in rows.OrderBy(l => l.PlannedDate).ThenBy(l => l.Number))
        {
            if (!byId.TryGetValue(line.Id, out ProductionLineSummary? summary))
            {
                continue;
            }

            (int? coverage, int missing) = line.IsApproved && supply.TryGetValue(line.Id, out LineSupplyState? state) ? Coverage(state) : (null, 0);
            cards.Add(new KitchenBoardCard(CostVisibility.Redact(summary, money), LaneOf(line.Status), coverage, missing));
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        DateTime soon = now.AddHours(24);
        IQueryable<Kitchen.Domain.Meals.MealBatch> batchQuery = db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.RemainingQty > 0 && b.UseByUtc > now && b.UseByUtc <= soon);
        if (query.KitchenId is { } bk)
        {
            batchQuery = batchQuery.Where(b => b.KitchenId == bk);
        }

        var batchRows = await batchQuery.AsNoTracking().OrderBy(b => b.UseByUtc).ThenBy(b => b.Id).Take(50)
            .Select(b => new { b.Id, b.Number, b.MealId, b.RemainingQty, b.UseByUtc }).ToListAsync(ct);
        List<Guid> batchMeals = [.. batchRows.Select(b => b.MealId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => batchMeals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        List<KitchenBoardBatch> expiring = [.. batchRows.Select(b => new KitchenBoardBatch(
            b.Id, b.Number, b.MealId, mealNames.GetValueOrDefault(b.MealId), b.RemainingQty, b.UseByUtc,
            decimal.Round((decimal)(b.UseByUtc - now).TotalHours, 1)))];

        List<ProductionLine> today = [.. rows.Where(l => l.PlannedDate == date)];
        return new KitchenBoard(date, query.KitchenId, cards, expiring, today.Sum(l => l.PlannedServings), today.Sum(l => l.ProducedServings));
    }

    private static string LaneOf(ProductionLineStatus status) => status switch
    {
        ProductionLineStatus.Ready => Ready,
        ProductionLineStatus.PartiallyProduced or ProductionLineStatus.ToClose => InProduction,
        ProductionLineStatus.Produced or ProductionLineStatus.ClosedShort => Done,
        _ => Waiting,
    };

    /// <summary>The lowest, over the line's items, of (retained + shared given) ÷ (required − consumed), capped at 100 %; and how
    /// many items are short.</summary>
    private static (int? Coverage, int Missing) Coverage(LineSupplyState state)
    {
        decimal lowest = 1m;
        int missing = 0;
        bool any = false;
        foreach (LineItemSupply i in state.Items)
        {
            decimal need = i.Required - i.Consumed;
            if (need <= 0)
            {
                continue;
            }

            any = true;
            decimal share = Math.Min(1m, (i.Retained + i.FromShared) / need);
            if (share < 1m)
            {
                missing++;
            }

            lowest = Math.Min(lowest, share);
        }

        return any ? ((int)Math.Floor(Math.Max(0, lowest) * 100), missing) : (null, 0);
    }
}
