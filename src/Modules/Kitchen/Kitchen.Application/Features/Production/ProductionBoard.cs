using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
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

/// <summary>K-R0 (kitchen redesign, dashboard B); KL-A4: no warehouse filter (all production), a search (line number, line name or
/// meal name), and each card's display status (the board list groups by the five statuses). The production board of one day - every open line planned on or before the day,
/// plus the lines finished that day, each in its lane (Waiting / Ready / InProduction / Done), with the share of its open servings
/// its retained materials cover, and the meal batches that expire within 24 hours. Set-based: a fixed number of queries.</summary>
internal sealed class GetKitchenBoardValidator : AbstractValidator<GetKitchenBoardQuery>
{
    public GetKitchenBoardValidator() => RuleFor(q => q.Search).MaximumLength(100);
}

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
        if (LikePattern.Contains(query.Search) is { } pattern)
        {
            IQueryable<Guid> meals = db.Meals.Where(m => EF.Functions.ILike(m.NameAr, pattern, LikePattern.EscapeChar)).Select(m => m.Id);
            scoped = scoped.Where(l => EF.Functions.ILike(l.Number, pattern, LikePattern.EscapeChar) || meals.Contains(l.MealId)
                || l.NameAr != null && EF.Functions.ILike(l.NameAr, pattern, LikePattern.EscapeChar));
        }

        IQueryable<Guid> open = scoped.Where(l => l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort
            && l.Status != ProductionLineStatus.Cancelled && l.PlannedDate <= date).Select(l => l.Id);
        IQueryable<Guid> done = scoped.Where(l => l.Status == ProductionLineStatus.Produced || l.Status == ProductionLineStatus.ClosedShort)
            .Where(l => (l.ClosedAtUtc ?? l.LastRunAtUtc) >= dayStart && (l.ClosedAtUtc ?? l.LastRunAtUtc) < dayEnd).Select(l => l.Id);
        IQueryable<ProductionLine> lines = scoped.Where(l => open.Contains(l.Id) || done.Contains(l.Id));

        List<ProductionLine> rows = await lines.AsNoTracking().Take(500).ToListAsync(ct);
        List<Guid> ids = [.. rows.Select(l => l.Id)];
        List<ProductionLineSummary> summaries = await ProductionReads.LinesAsync(db, scoped.Where(l => ids.Contains(l.Id)), ct);
        var byId = summaries.ToDictionary(s => s.Id);

        // Coverage reads the ONE allocation (LineReadiness, SU-6) so the board agrees with the Ready status: what the line retains
        // plus the shared stock it is given, against what it still needs. One allocation for the store.
        Dictionary<Guid, LineSupplyState> supply = [];
        if (rows.Any(l => l.IsApproved) && await stock.GetStoreAsync(ct) is { } store)
        {
            foreach ((Guid lineId, LineSupplyState state) in await LineReadiness.AllocateAsync(db, stock, purchaseOrders, store.WarehouseId, null, ct))
            {
                supply[lineId] = state;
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
            cards.Add(new KitchenBoardCard(CostVisibility.Redact(summary, money), LaneOf(line.Status), coverage, missing, LineStatusView.Display(line.Status).ToString()));
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        DateTime soon = now.AddHours(24);
        IQueryable<Kitchen.Domain.Meals.MealBatch> batchQuery = db.MealBatches.ApplyKitchenScope(kitchenContext)
            .Where(b => b.RemainingQty > 0 && b.UseByUtc > now && b.UseByUtc <= soon);
        var batchRows = await batchQuery.AsNoTracking().OrderBy(b => b.UseByUtc).ThenBy(b => b.Id).Take(50)
            .Select(b => new { b.Id, b.Number, b.MealId, b.RemainingQty, b.UseByUtc }).ToListAsync(ct);
        List<Guid> batchMeals = [.. batchRows.Select(b => b.MealId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => batchMeals.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        List<KitchenBoardBatch> expiring = [.. batchRows.Select(b => new KitchenBoardBatch(
            b.Id, b.Number, b.MealId, mealNames.GetValueOrDefault(b.MealId), b.RemainingQty, b.UseByUtc,
            decimal.Round((decimal)(b.UseByUtc - now).TotalHours, 1)))];

        List<ProductionLine> today = [.. rows.Where(l => l.PlannedDate == date)];
        return new KitchenBoard(date, cards, expiring, today.Sum(l => l.PlannedServings), today.Sum(l => l.ProducedServings));
    }

    private static string LaneOf(ProductionLineStatus status) => LineStatusView.Display(status) switch
    {
        ProductionLineStatus.Ready => Ready,
        ProductionLineStatus.InProduction => InProduction,
        ProductionLineStatus.Produced => Done,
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
