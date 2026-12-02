using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Planning;

/// <summary>KV2-K5: builds the planning reads (season overview, meal plan, operational plans) set-based - a fixed number of
/// queries whatever the row count - and every figure through <see cref="PlanFigures"/>.</summary>
internal sealed class PlanningReader(KitchenDbContext db, IKitchenContext kitchenContext)
{
    private sealed record LineRow(
        Guid Id, string Number, Guid RequestId, DateOnly PlannedDate, int PlannedServings, int ProducedServings, ProductionLineStatus Status,
        Guid? OperationalPlanId, Guid? MealPlanId);

    public async Task<IReadOnlyList<MealPlanRow>> MealPlansAsync(IQueryable<SeasonMealPlan> mealPlans, CancellationToken ct)
    {
        List<SeasonMealPlan> mps = await mealPlans.AsNoTracking().ToListAsync(ct);
        if (mps.Count == 0)
        {
            return [];
        }

        List<Guid> mpIds = [.. mps.Select(m => m.Id)];
        List<OperationalPlan> plans = await db.OperationalPlans.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(p => mpIds.Contains(p.MealPlanId)).OrderBy(p => p.FromDate).ThenBy(p => p.Number).ToListAsync(ct);
        List<LineRow> lines = await LinesAsync(db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => l.MealPlanId != null && mpIds.Contains(l.MealPlanId.Value)), ct);
        Dictionary<Guid, string> meals = await MealNamesAsync(mps.Select(m => m.MealId), ct);

        List<MealPlanRow> rows = [];
        foreach (SeasonMealPlan mp in mps)
        {
            List<LineRow> mealLines = [.. lines.Where(l => l.MealPlanId == mp.Id)];
            List<OperationalPlanDetail> details = [.. plans.Where(p => p.MealPlanId == mp.Id)
                .Select(p => Detail(p, meals, mealLines.Where(l => l.OperationalPlanId == p.Id).ToList()))];
            List<(OperationalPlan, OperationalPlanFigures)> figures =
                [.. plans.Where(p => p.MealPlanId == mp.Id).Zip(details, (p, d) => (p, d.Plan.Figures))];
            int actual = mealLines.Sum(l => l.ProducedServings);
            int unplanned = mealLines.Where(l => l.OperationalPlanId is null).Sum(l => l.ProducedServings);
            MealPlanFigures mf = PlanFigures.ForMealPlan(mp.Target, figures, actual, unplanned);
            rows.Add(new MealPlanRow(
                new MealPlanSummary(mp.Id, mp.KitchenId, mp.SeasonId, mp.MealId, meals.GetValueOrDefault(mp.MealId), mp.Target, mp.IsAuto, mp.Notes, mf),
                details,
                [.. mealLines.Where(l => l.OperationalPlanId is null).Select(Item)]));
        }

        return rows;
    }

    public async Task<IReadOnlyList<OperationalPlanDetail>> PlansAsync(IQueryable<OperationalPlan> query, bool withLines, CancellationToken ct)
    {
        List<OperationalPlan> plans = await query.AsNoTracking().ToListAsync(ct);
        if (plans.Count == 0)
        {
            return [];
        }

        List<Guid> ids = [.. plans.Select(p => p.Id)];
        List<LineRow> lines = await LinesAsync(db.ProductionLines.ApplyKitchenScope(kitchenContext)
            .Where(l => l.OperationalPlanId != null && ids.Contains(l.OperationalPlanId.Value)), ct);
        Dictionary<Guid, string> meals = await MealNamesAsync(plans.Select(p => p.MealId), ct);
        return [.. plans.Select(p =>
        {
            OperationalPlanDetail d = Detail(p, meals, [.. lines.Where(l => l.OperationalPlanId == p.Id)]);
            return withLines ? d : d with { Lines = [] };
        })];
    }

    private static OperationalPlanDetail Detail(OperationalPlan p, Dictionary<Guid, string> meals, List<LineRow> lines)
    {
        OperationalPlanFigures f = PlanFigures.ForPlan(p, lines.Sum(l => l.ProducedServings));
        return new OperationalPlanDetail(
            new OperationalPlanSummary(
                p.Id, p.Number, p.KitchenId, p.SeasonId, p.MealPlanId, p.MealId, meals.GetValueOrDefault(p.MealId), p.NameAr, p.FromDate, p.ToDate,
                p.Description, p.Status.ToString(), p.EndedOn, p.Status is Domain.Enums.OperationalPlanStatus.Closed or Domain.Enums.OperationalPlanStatus.Cancelled
                    ? PlanFigures.ReasonKey(p) : null,
                p.MissedReasonText, p.CancelReason, f, lines.Count),
            [.. lines.OrderBy(l => l.PlannedDate).ThenBy(l => l.Number).Select(Item)]);
    }

    private static PlanLineItem Item(LineRow l) =>
        new(l.Id, l.Number, l.RequestId, l.PlannedDate, l.PlannedServings, l.ProducedServings, l.Status.ToString(), l.OperationalPlanId);

    private static Task<List<LineRow>> LinesAsync(IQueryable<ProductionLine> query, CancellationToken ct) =>
        query.AsNoTracking()
            .Select(l => new LineRow(l.Id, l.Number, l.RequestId, l.PlannedDate, l.PlannedServings, l.ProducedServings, l.Status, l.OperationalPlanId, l.MealPlanId))
            .ToListAsync(ct);

    private async Task<Dictionary<Guid, string>> MealNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        List<Guid> list = [.. ids.Distinct()];
        return await db.Meals.AsNoTracking().Where(m => list.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
    }
}
