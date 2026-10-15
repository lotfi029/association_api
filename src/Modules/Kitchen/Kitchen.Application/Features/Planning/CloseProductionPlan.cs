using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class CloseProductionPlanValidator : AbstractValidator<CloseProductionPlanCommand>
{
    public CloseProductionPlanValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Plans.Approve (the entity's own doc comment: "Close is manual, gated on
/// Kitchen.Plans.Approve" - there is no separate Close permission). Approved-only; with open orders it behaves as before
/// (recorded, rev R3). FIX-1 (A5/D1): the plan's still-open Draft/Submitted material requests are cancelled with it (their
/// orders become MaterialsRejected through readiness, A3), and its open purchase orders are returned - not cancelled, they
/// belong to Inventory and the season close check still lists them.</summary>
internal sealed class CloseProductionPlanHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : ICommandHandler<CloseProductionPlanCommand, ClosePlanResult>
{
    private static readonly string[] OpenPurchaseOrderStatuses = ["Draft", "Sent", "PartiallyReceived"];

    public async Task<Result<ClosePlanResult>> HandleAsync(CloseProductionPlanCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (plan is null)
        {
            return Result.Failure<ClosePlanResult>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ClosePlanResult>(scope.Error);
        }

        if (plan.Status != ProductionPlanStatus.Approved)
        {
            return Result.Failure<ClosePlanResult>(PlanErrors.NotApproved);
        }

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, plan.KitchenId, ct);

        // KX (plan §3.5, finding 15): an extra still pending approval on one of the plan's live orders - approve or reject it
        // first. KXF-2 (L1): checked AFTER the readiness lock, so an extra created concurrently is seen or waits.
        if (await db.ProductionExtras.ApplyKitchenScope(kitchenContext).AnyAsync(e => e.PlanId == plan.Id && e.Status == ExtraStatus.PendingApproval
                && db.ProductionOrders.Any(o => o.Id == e.ProductionOrderId && o.Status != ProductionOrderStatus.Cancelled), ct))
        {
            return Result.Failure<ClosePlanResult>(ExtraErrors.PendingOnPlan);
        }

        plan.Close();
        List<MaterialRequest> open = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .Where(r => r.SourcePlanId == plan.Id && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted))
            .ToListAsync(ct);
        foreach (MaterialRequest request in open)
        {
            request.Cancel();
        }

        await db.SaveChangesAsync(ct);
        if (open.Count > 0)
        {
            // FIX-4 (m1): one readiness pass for the kitchen (under its readiness lock) - the orders linked to the cancelled
            // requests become MaterialsRejected, and every other waiting group is re-checked in the same pass.
            await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, plan.KitchenId, OrganizationCalendar.Today(timeProvider), ct);
            await db.SaveChangesAsync(ct);
        }

        Guid[] lineIds = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id).Select(l => l.Id).ToArrayAsync(ct);
        List<Guid> poIds = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.PlanLineId != null && lineIds.Contains(o.PlanLineId!.Value) && o.PurchaseOrderId != null)
            .Select(o => o.PurchaseOrderId!.Value)
            .ToListAsync(ct);
        if (plan.PurchaseOrderId is { } planPo)
        {
            poIds.Add(planPo);
        }

        // KX (C8): the plan's extras' purchase orders are reported too (not cancelled - Inventory's).
        poIds.AddRange(await db.ProductionExtras.ApplyKitchenScope(kitchenContext)
            .Where(e => e.PlanId == plan.Id && e.PurchaseOrderId != null).Select(e => e.PurchaseOrderId!.Value).ToListAsync(ct));

        Guid[] distinct = [.. poIds.Distinct()];
        List<Guid> openPurchaseOrders = distinct.Length == 0
            ? []
            : [.. (await purchaseOrders.GetAsync(distinct, ct)).Where(p => OpenPurchaseOrderStatuses.Contains(p.Status)).Select(p => p.Id)];

        return Result.Success(new ClosePlanResult([.. open.Select(r => r.Id)], openPurchaseOrders));
    }
}
