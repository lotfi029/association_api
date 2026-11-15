using BuildingBlocks;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Planning;

/// <summary>
/// KV2-K5 (BRD OP-7, D5 + D7): the end and late-production rules of operational plans, in one place.
/// <list type="bullet">
/// <item><see cref="EndDueAsync"/> - the daily job (and season close, <c>force</c>): an open plan whose end date has passed
/// ends - actual ≥ planned → Completed, else Closed with missed frozen and the system reason. Idempotent.</item>
/// <item><see cref="ReevaluateAsync"/> - after a confirmed run (or a run delete) of a linked line: late production turns a
/// Closed plan Completed, a run delete turns it back; a not-yet-ended Completed plan that falls below goes back to
/// InProgress. Final once the season is Closed.</item>
/// </list>
/// <para>Readiness lock: <see cref="EndDueAsync"/> takes <see cref="KitchenReadinessLock"/> per kitchen (id order) itself;
/// <see cref="ReevaluateAsync"/> runs only under a caller that holds it (check-readiness-lock lists it as a trigger).</para>
/// <para><b>AMS0002 (non-handler list):</b> both read <c>OperationalPlans</c>/<c>ProductionLines</c> unscoped - the job is
/// system-wide with no caller to scope by, and the reevaluation reads only the plans named by a caller that already passed
/// its kitchen scope check (per-method pragmas).</para>
/// </summary>
internal static class PlanEvaluator
{
    public const string EndedNoteAr = "انتهت مدة الخطة";
    public const string LateNoteAr = "إعادة تقييم بعد تغيّر الإنتاج";
    public const string SeasonClosedNoteAr = "إغلاق الموسم";

#pragma warning disable AMS0002 // see class doc: system-wide job / season close; no caller to scope by
    /// <summary>Ends every open plan due as of <paramref name="asOf"/> (end date before it), or - with
    /// <paramref name="seasonId"/> and <c>force</c> - every open plan of that season. Saves. Returns how many changed.</summary>
    public static async Task<int> EndDueAsync(KitchenDbContext db, DateOnly asOf, Guid? seasonId, bool force, DateTime nowUtc, CancellationToken ct)
    {
        IQueryable<OperationalPlan> due = db.OperationalPlans
            .Where(p => p.Status == OperationalPlanStatus.Approved || p.Status == OperationalPlanStatus.InProgress);
        due = seasonId is { } sid ? due.Where(p => p.SeasonId == sid) : due;
        if (!force)
        {
            due = due.Where(p => p.ToDate < asOf);
        }

        List<Guid> kitchens = await due.Select(p => p.KitchenId).Distinct().OrderBy(k => k).ToListAsync(ct);
        int changed = 0;
        foreach (Guid kitchenId in kitchens)
        {
            await KitchenReadinessLock.AcquireAsync(db, kitchenId, ct);
            List<OperationalPlan> plans = await due.Where(p => p.KitchenId == kitchenId).OrderBy(p => p.Id).ToListAsync(ct);
            Dictionary<Guid, int> actual = await ActualAsync(db, plans.Select(p => p.Id).ToList(), ct);
            foreach (OperationalPlan plan in plans)
            {
                OperationalPlanStatus from = plan.Status;
                if (plan.EndIfDue(actual.GetValueOrDefault(plan.Id), asOf, force))
                {
                    db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(
                        plan.Id, from, plan.Status, force ? SeasonClosedNoteAr : EndedNoteAr, null, nowUtc));
                    changed++;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>Re-checks the named plans after their actual changed (the caller saved the line change first). Does not save.
    /// A plan in a Closed season is final and never changes.</summary>
    public static async Task ReevaluateAsync(KitchenDbContext db, IReadOnlyCollection<Guid> planIds, Guid? employeeId, DateTime nowUtc, CancellationToken ct)
    {
        if (planIds.Count == 0)
        {
            return;
        }

        List<OperationalPlan> plans = await db.OperationalPlans
            .Where(p => planIds.Contains(p.Id) && db.Seasons.Any(s => s.Id == p.SeasonId && s.Status != SeasonStatus.Closed))
            .ToListAsync(ct);
        Dictionary<Guid, int> actual = await ActualAsync(db, plans.Select(p => p.Id).ToList(), ct);
        foreach (OperationalPlan plan in plans)
        {
            OperationalPlanStatus from = plan.Status;
            int a = actual.GetValueOrDefault(plan.Id);
            bool moved = plan.Reevaluate(a) || a < plan.PlannedQty && plan.ReopenIfNotEnded();
            if (moved)
            {
                db.OperationalPlanHistory.Add(OperationalPlanHistory.Record(plan.Id, from, plan.Status, LateNoteAr, employeeId, nowUtc));
            }
        }
    }

    /// <summary>§8.1 Actual: Σ produced servings of the lines linked to each plan.</summary>
    public static async Task<Dictionary<Guid, int>> ActualAsync(KitchenDbContext db, IReadOnlyCollection<Guid> planIds, CancellationToken ct) =>
        planIds.Count == 0
            ? []
            : (await db.ProductionLines
                .Where(l => l.OperationalPlanId != null && planIds.Contains(l.OperationalPlanId.Value))
                .GroupBy(l => l.OperationalPlanId!.Value)
                .Select(g => new { g.Key, Sum = g.Sum(l => l.ProducedServings) })
                .ToListAsync(ct))
              .ToDictionary(x => x.Key, x => x.Sum);
#pragma warning restore AMS0002
}
