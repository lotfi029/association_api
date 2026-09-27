using Kitchen.Contracts;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Production;

/// <summary>KW-A (K7, R5): closes a plan automatically once its production is done. Called after a
/// successful Produce AND after a Cancel of a plan order, inside the caller's own transaction (it
/// saves first so the caller's status change is visible). The plan closes when all of these hold:
/// it is Approved; every plan line has had an order (a line never released keeps the plan open);
/// no order is still open (Draft, AwaitingMaterials, Ready, MaterialsRejected); and at least one
/// order is Produced. A line whose orders were all cancelled counts as settled - R5's literal
/// "every line has a non-cancelled order" would make "cancel the last open order while the rest are
/// Produced → the plan closes" impossible, so the rule is read this way (recorded in PROGRESS).
/// Reads go through <c>ApplyKitchenScope</c>; the caller has already passed the writable scope check.</summary>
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
