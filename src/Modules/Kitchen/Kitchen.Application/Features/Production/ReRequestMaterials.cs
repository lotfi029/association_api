using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Extras;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class ReRequestMaterialsValidator : AbstractValidator<ReRequestMaterialsCommand>
{
    public ReRequestMaterialsValidator() =>
        RuleFor(c => c)
            .Must(c => (c.MaterialRequestId is not null) ^ (c.PlanId is not null))
            .WithName("materialRequestId")
            .WithMessage("يجب تحديد طلب المواد أو الخطة، وليس كليهما.");
}

/// <summary>
/// Kitchen.Plans.Approve. KW-A (K6), widened by R2, ported to links by SE-A2 (C4). Two forms, exactly one:
/// <list type="bullet">
/// <item><c>?materialRequestId=</c> - a Rejected request's MaterialsRejected orders (those with an active
/// link to it) (<c>Request.NotFound</c>; not Rejected, or no such orders → <c>Production.NotRejected</c>).</item>
/// <item><c>?planId=</c> (R2) - the plan's MaterialsRejected orders PLUS its AwaitingMaterials orders with
/// <b>no open linked request</b> (Draft/Submitted/PartiallyIssued): they were waiting on another plan's
/// in-transit delivery, or their requests are in but the stock is gone, and nothing else would ever
/// re-request for them.</item>
/// </list>
/// Then the shared shortfall for those orders' plan lines: a shortfall → a new Submitted <b>ReRequest</b>
/// request; each target's active links to Rejected requests are superseded, the target re-awaits, and it is
/// linked to the new request; none → the targets wait with nothing new and the readiness pass makes them
/// Ready if the kitchen already holds everything. A plan that already has a live ReRequest →
/// <c>Plan.ShortageRequestExists</c> (the widened live-request index, R6).
/// </summary>
internal sealed class ReRequestMaterialsHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider, IPurchaseOrderDirectory purchaseOrders)
    : ICommandHandler<ReRequestMaterialsCommand, ReleasePlanResult>
{
    public async Task<Result<ReleasePlanResult>> HandleAsync(ReRequestMaterialsCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan;
        List<ProductionOrder> targets;

        if (command.MaterialRequestId is { } requestId)
        {
            MaterialRequest? rejected = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct);
            if (rejected is null)
            {
                return Result.Failure<ReleasePlanResult>(RequestErrors.NotFound);
            }

            Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, rejected.KitchenId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<ReleasePlanResult>(scope.Error);
            }

            Result season = await SeasonGuard.RequireActiveAsync(db, rejected.KitchenId, ct);
            if (season.IsFailure)
            {
                return Result.Failure<ReleasePlanResult>(season.Error);
            }

            // KX (C6, X-D21): an Extra request is re-requested on its own - a new Extra request for the same extra.
            if (rejected.Purpose == MaterialRequestPurpose.Extra)
            {
                if (rejected.Status is not (MaterialRequestStatus.Rejected or MaterialRequestStatus.Cancelled))
                {
                    return Result.Failure<ReleasePlanResult>(ProductionErrors.NotRejected);
                }

                await KitchenReadinessLock.AcquireAsync(db, rejected.KitchenId, ct);
                Result<(Guid OrderId, MaterialRequest Request)> extraRequest = await ExtraDocuments.ReRequestAsync(db, purchaseOrders, rejected, ct);
                if (extraRequest.IsFailure)
                {
                    return Result.Failure<ReleasePlanResult>(extraRequest.Error);
                }

                await db.SaveChangesAsync(ct);
                await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, rejected.KitchenId, OrganizationCalendar.Today(timeProvider), ct);
                await db.SaveChangesAsync(ct);
                return Result.Success(new ReleasePlanResult([extraRequest.Value.OrderId], extraRequest.Value.Request.Id, extraRequest.Value.Request.Number));
            }

            // FIX-1 (A3): a Cancelled request is re-requested the same way as a Rejected one.
            if (rejected.Status is not (MaterialRequestStatus.Rejected or MaterialRequestStatus.Cancelled) || rejected.SourcePlanId is null)
            {
                return Result.Failure<ReleasePlanResult>(ProductionErrors.NotRejected);
            }

            plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == rejected.SourcePlanId, ct);
            IQueryable<Guid> linked = db.ProductionOrderRequests
                .Where(l => l.MaterialRequestId == requestId && l.IsActive)
                .Select(l => l.ProductionOrderId);
            targets = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
                .Where(o => linked.Contains(o.Id) && o.Status == ProductionOrderStatus.MaterialsRejected)
                .ToListAsync(ct);
        }
        else
        {
            plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.PlanId, ct);
            if (plan is null)
            {
                return Result.Failure<ReleasePlanResult>(PlanErrors.NotFound);
            }

            Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<ReleasePlanResult>(scope.Error);
            }

            Result season = await SeasonGuard.RequireActiveAsync(db, plan.KitchenId, ct);
            if (season.IsFailure)
            {
                return Result.Failure<ReleasePlanResult>(season.Error);
            }

            Guid[] planLineIds = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id).Select(l => l.Id).ToArrayAsync(ct);
            IQueryable<Guid> withOpenRequest = db.ProductionOrderRequests
                .Where(l => l.IsActive)
                .Join(db.MaterialRequests, l => l.MaterialRequestId, r => r.Id, (l, r) => new { l.ProductionOrderId, r.Status })
                .Where(x => x.Status == MaterialRequestStatus.Draft || x.Status == MaterialRequestStatus.Submitted || x.Status == MaterialRequestStatus.PartiallyIssued)
                .Select(x => x.ProductionOrderId);
            targets = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
                .Where(o => o.PlanLineId != null && planLineIds.Contains(o.PlanLineId!.Value)
                    && (o.Status == ProductionOrderStatus.MaterialsRejected
                        || o.Status == ProductionOrderStatus.AwaitingMaterials && !withOpenRequest.Contains(o.Id)))
                .ToListAsync(ct);
        }

        if (plan is null)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.NotFound);
        }

        // FIX-1 (C6): a Closed plan is final - nothing more is requested for it.
        if (plan.Status == ProductionPlanStatus.Closed)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.Closed);
        }

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, plan.KitchenId, ct);

        if (targets.Count == 0)
        {
            return Result.Failure<ReleasePlanResult>(ProductionErrors.NotRejected);
        }

        bool hasLiveReRequest = await db.MaterialRequests.AnyAsync(r =>
            r.SourcePlanId == plan.Id && r.Purpose == MaterialRequestPurpose.ReRequest
            && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued),
            ct);
        if (hasLiveReRequest)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.ShortageRequestExists);
        }

        Guid[] targetLineIds = [.. targets.Select(o => o.PlanLineId!.Value)];
        IReadOnlyList<(Guid ProductId, decimal Qty)> shortfall =
            await PlanShortageCalculator.ShortfallAsync(db, kitchenContext, plan, targetLineIds, OrganizationCalendar.Today(timeProvider), ct);

        MaterialRequest? request = null;
        if (shortfall.Count > 0)
        {
            Result<ShortageRequest> createdResult = await ShortageRequestFactory.CreateAsync(
                db, plan, shortfall, submit: true, MaterialRequestPurpose.ReRequest, sourcePurchaseOrderId: null, ct);
            if (createdResult.IsFailure)
            {
                return createdResult.Error;
            }

            ShortageRequest created = createdResult.Value!;
            db.MaterialRequests.Add(created.Request);
            db.MaterialRequestLines.AddRange(created.Lines);
            request = created.Request;
        }

        // The rejected or cancelled (FIX-1 A3) requests these orders were linked to are replaced - supersede those links
        // so readiness stops looking at them (the links stay, inactive, as history).
        Guid[] targetIds = [.. targets.Select(o => o.Id)];
        List<ProductionOrderRequest> rejectedLinks = await db.ProductionOrderRequests
            .Where(l => targetIds.Contains(l.ProductionOrderId) && l.IsActive)
            .Join(
                // KX (X-D15): an Extra request's rejection is the extra's own - re-requested by its own id (C6), never here.
                db.MaterialRequests.Where(r => (r.Status == MaterialRequestStatus.Rejected || r.Status == MaterialRequestStatus.Cancelled)
                    && r.Purpose != MaterialRequestPurpose.Extra),
                l => l.MaterialRequestId, r => r.Id, (l, r) => l)
            .ToListAsync(ct);
        foreach (ProductionOrderRequest link in rejectedLinks)
        {
            link.Supersede();
        }

        foreach (ProductionOrder order in targets)
        {
            Result reawaited = order.ReawaitMaterials();
            if (reawaited.IsFailure)
            {
                return Result.Failure<ReleasePlanResult>(reawaited.Error);
            }
        }

        if (request is not null)
        {
            Result<List<ProductionOrderRequest>> links = targets.Select(o => ProductionOrderRequest.Create(o.Id, request.Id)).Collect();
            if (links.IsFailure)
            {
                return links.Error;
            }

            db.ProductionOrderRequests.AddRange(links.Value!);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg && pg.ConstraintName == "IX_MaterialRequests_SourcePlanId_Live")
        {
            // R6: aborted transaction - return at once, no further DB command.
            return Result.Failure<ReleasePlanResult>(PlanErrors.ShortageRequestExists);
        }

        if (request is null)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, plan.KitchenId, OrganizationCalendar.Today(timeProvider), ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success(new ReleasePlanResult([.. targets.Select(o => o.Id)], request?.Id, request?.Number));
    }
}
