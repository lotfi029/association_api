using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Production;

/// <summary>KW-A (K7, R5), changed by FIX-1 (A5/D1): closes a plan automatically once its production is done - called
/// only after a successful <b>Produce</b> (never after a Cancel: a cancelled line may be released again, and Closed is
/// final; the plan detail's <c>CanClose</c> + the manual Close cover that case). Runs inside the caller's own transaction
/// (it saves first so the caller's status change is visible) under the kitchen's readiness lock (FIX-1 C7, re-entrant).
/// The plan closes when all of these hold: it is Approved; every plan line has had an order (a line never released
/// keeps the plan open); no order is still open (Draft, AwaitingMaterials, Ready, MaterialsRejected, AwaitingPurchase);
/// and at least one order is Produced. Reads go through <c>ApplyKitchenScope</c>; the caller has already passed the
/// writable scope check.</summary>
internal static class PlanCompletion
{
    public static async Task TryCloseAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid? planLineId, CancellationToken ct)
    {
        if (planLineId is null)
        {
            return;
        }

        await db.SaveChangesAsync(ct);

        Guid planId = await db.ProductionPlanLines.Where(l => l.Id == planLineId).Select(l => l.PlanId).FirstOrDefaultAsync(ct);
        ProductionPlan? plan = await db.ProductionPlans.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(p => p.Id == planId, ct);
        if (plan is null || plan.Status != ProductionPlanStatus.Approved)
        {
            return;
        }

        await KitchenReadinessLock.AcquireAsync(db, plan.KitchenId, ct);

        Guid[] lineIds = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id).Select(l => l.Id).ToArrayAsync(ct);
        List<ProductionOrder> planOrders = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.PlanLineId != null && lineIds.Contains(o.PlanLineId!.Value))
            .ToListAsync(ct);

        bool everyLineHadOrder = lineIds.All(id => planOrders.Any(o => o.PlanLineId == id));
        bool noneOpen = planOrders.All(o => !o.IsOpen);
        bool anyProduced = planOrders.Any(o => o.Status == ProductionOrderStatus.Produced);
        if (everyLineHadOrder && noneOpen && anyProduced)
        {
            plan.Close();
            await db.SaveChangesAsync(ct);
        }
    }
}
