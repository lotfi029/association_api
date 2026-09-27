using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class ReleaseProductionPlanValidator : AbstractValidator<ReleaseProductionPlanCommand>
{
    public ReleaseProductionPlanValidator() => RuleFor(c => c.PlanId).NotEmpty();
}

/// <summary>
/// Kitchen.Plans.Approve. KW-A (K4): releases a plan to production in one transaction
/// (<c>DomainEventDispatchDecorator</c>'s own) - it orchestrates the existing pieces rather than
/// rewriting them:
/// <list type="number">
/// <item>Load and scope-check (writable). Closed → <c>Plan.Closed</c>; Draft → approved first (it
/// needs at least one line - otherwise <c>Plan.NothingToGenerate</c> below).</item>
/// <item>Orders: new ones for the lines with no live order (<see cref="PlanOrderFactory"/>), and - R3 -
/// the plan's existing Draft orders with a <c>PlanLineId</c> (left by the old generate-orders) are
/// ADOPTED: same status and request as the new ones, and their needs are in the shortfall.
/// <c>Plan.NothingToGenerate</c> only when there is neither.</item>
/// <item>Request: a live request for this plan is reused (submitted if still Draft); otherwise the
/// shortfall of the new + adopted orders' lines (<see cref="PlanShortageCalculator"/>) becomes a new,
/// Submitted request. R6: a 23505 on <c>IX_MaterialRequests_SourcePlanId_Live</c> returns
/// <c>Plan.ShortageRequestExists</c> immediately - Postgres has aborted the transaction, so no further
/// command is sent and the decorator rolls back.</item>
/// <item>Status: with a request, AwaitingMaterials on it; without one, AwaitingMaterials with no
/// request, then <see cref="ProductionReadinessService.RefreshForKitchenAsync"/> - Ready if the kitchen
/// already holds everything (with R1's reservation), otherwise they wait for in-transit stock.</item>
/// </list>
/// </summary>
internal sealed class ReleaseProductionPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : ICommandHandler<ReleaseProductionPlanCommand, ReleasePlanResult>
{
    public async Task<Result<ReleasePlanResult>> HandleAsync(ReleaseProductionPlanCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ReleasePlanResult>(scope.Error);
        }

        if (plan.Status == ProductionPlanStatus.Closed)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.Closed);
        }

        List<ProductionPlanLine> lines = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.NothingToGenerate);
        }

        if (plan.Status == ProductionPlanStatus.Draft)
        {
            plan.Approve();
        }

        Guid[] lineIds = [.. lines.Select(l => l.Id)];
        List<ProductionOrder> liveOrders = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.PlanLineId != null && lineIds.Contains(o.PlanLineId!.Value) && o.Status != ProductionOrderStatus.Cancelled)
            .ToListAsync(ct);

        // R3: Draft plan orders from the old generate-orders are adopted, not left producible with no
        // materials check.
        List<ProductionOrder> adopted = [.. liveOrders.Where(o => o.Status == ProductionOrderStatus.Draft)];
        List<ProductionPlanLine> toGenerate = [.. lines.Where(l => liveOrders.All(o => o.PlanLineId != l.Id))];

        if (toGenerate.Count == 0 && adopted.Count == 0)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.NothingToGenerate);
        }

        List<ProductionOrder> targets = [.. adopted];
        if (toGenerate.Count > 0)
        {
            Result<PlanOrderBatch> batch = await PlanOrderFactory.CreateAsync(db, plan, toGenerate, ct);
            if (batch.IsFailure)
            {
                return Result.Failure<ReleasePlanResult>(batch.Error);
            }

            db.ProductionOrders.AddRange(batch.Value!.Orders);
            db.ProductionOrderLines.AddRange(batch.Value.Lines);
            targets.AddRange(batch.Value.Orders);
        }

        MaterialRequest? request = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r =>
            r.SourcePlanId == plan.Id
            && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued),
            ct);

        if (request is not null)
        {
            if (request.Status == MaterialRequestStatus.Draft)
            {
                // SubmitMaterialRequest's own guard: a request needs lines before it is submitted.
                bool hasLines = await db.MaterialRequestLines.AnyAsync(l => l.RequestId == request.Id, ct);
                if (!hasLines)
                {
                    return Result.Failure<ReleasePlanResult>(RequestErrors.NoItems);
                }

                request.Submit();
            }
        }
        else
        {
            Guid[] targetLineIds = [.. targets.Select(o => o.PlanLineId!.Value)];
            IReadOnlyList<(Guid ProductId, decimal Qty)> shortfall =
                await PlanShortageCalculator.ShortfallAsync(db, kitchenContext, plan, targetLineIds, ct);

            if (shortfall.Count > 0)
            {
                ShortageRequest created = await ShortageRequestFactory.CreateAsync(db, plan, shortfall, submit: true, ct);
                db.MaterialRequests.Add(created.Request);
                db.MaterialRequestLines.AddRange(created.Lines);
                request = created.Request;
            }
        }

        foreach (ProductionOrder order in targets)
        {
            Result awaited = order.AwaitMaterials(request?.Id);
            if (awaited.IsFailure)
            {
                return Result.Failure<ReleasePlanResult>(awaited.Error);
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg && pg.ConstraintName == "IX_MaterialRequests_SourcePlanId_Live")
        {
            // R6: the transaction is aborted - return at once, no further DB command; the decorator
            // rolls back on this failure Result.
            return Result.Failure<ReleasePlanResult>(PlanErrors.ShortageRequestExists);
        }

        if (request is null)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, plan.KitchenId, OrganizationCalendar.Today(timeProvider), ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success(new ReleasePlanResult([.. targets.Select(o => o.Id)], request?.Id, request?.Number));
    }
}
