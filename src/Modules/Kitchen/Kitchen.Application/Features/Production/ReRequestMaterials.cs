using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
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
/// Kitchen.Plans.Approve. KW-A (K6), widened by R2. Two forms, exactly one required:
/// <list type="bullet">
/// <item><c>?materialRequestId=</c> - a Rejected request's MaterialsRejected orders
/// (<c>Request.NotFound</c>; a request that isn't Rejected, or has no such orders →
/// <c>Production.NotRejected</c>).</item>
/// <item><c>?planId=</c> (R2) - the plan's MaterialsRejected orders PLUS its AwaitingMaterials orders
/// with no request: those were waiting on another plan's in-transit delivery, and nothing else would
/// ever re-request for them if that delivery's request is rejected or closed short
/// (<c>Plan.NotFound</c>; none → <c>Production.NotRejected</c>).</item>
/// </list>
/// Then the shared shortfall for those orders' plan lines: a shortfall → a new Submitted request and
/// every target re-awaits it; none → the targets wait with no request and the readiness pass makes
/// them Ready if the kitchen already holds everything (R1's reservation applies). A plan that already
/// has a live request → <c>Plan.ShortageRequestExists</c> (the one-live-request-per-plan index, R6).
/// </summary>
internal sealed class ReRequestMaterialsHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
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

            if (rejected.Status != MaterialRequestStatus.Rejected || rejected.SourcePlanId is null)
            {
                return Result.Failure<ReleasePlanResult>(ProductionErrors.NotRejected);
            }

            plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == rejected.SourcePlanId, ct);
            targets = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
                .Where(o => o.MaterialRequestId == requestId && o.Status == ProductionOrderStatus.MaterialsRejected)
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
            targets = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
                .Where(o => o.PlanLineId != null && planLineIds.Contains(o.PlanLineId!.Value)
                    && (o.Status == ProductionOrderStatus.MaterialsRejected
                        || o.Status == ProductionOrderStatus.AwaitingMaterials && o.MaterialRequestId == null))
                .ToListAsync(ct);
        }

        if (plan is null)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.NotFound);
        }

        if (targets.Count == 0)
        {
            return Result.Failure<ReleasePlanResult>(ProductionErrors.NotRejected);
        }

        bool hasLiveRequest = await db.MaterialRequests.AnyAsync(r =>
            r.SourcePlanId == plan.Id
            && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued),
            ct);
        if (hasLiveRequest)
        {
            return Result.Failure<ReleasePlanResult>(PlanErrors.ShortageRequestExists);
        }

        Guid[] targetLineIds = [.. targets.Select(o => o.PlanLineId!.Value)];
        IReadOnlyList<(Guid ProductId, decimal Qty)> shortfall =
            await PlanShortageCalculator.ShortfallAsync(db, kitchenContext, plan, targetLineIds, ct);

        MaterialRequest? request = null;
        if (shortfall.Count > 0)
        {
            ShortageRequest created = await ShortageRequestFactory.CreateAsync(db, plan, shortfall, submit: true, ct);
            db.MaterialRequests.Add(created.Request);
            db.MaterialRequestLines.AddRange(created.Lines);
            request = created.Request;
        }

        foreach (ProductionOrder order in targets)
        {
            Result reawaited = order.ReawaitMaterials(request?.Id);
            if (reawaited.IsFailure)
            {
                return Result.Failure<ReleasePlanResult>(reawaited.Error);
            }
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
            await ProductionReadinessService.RefreshForKitchenAsync(db, plan.KitchenId, OrganizationCalendar.Today(timeProvider), ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success(new ReleasePlanResult([.. targets.Select(o => o.Id)], request?.Id, request?.Number));
    }
}
