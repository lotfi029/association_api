using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class GenerateProductionOrdersValidator : AbstractValidator<GenerateProductionOrdersCommand>
{
    public GenerateProductionOrdersValidator() => RuleFor(c => c.PlanId).NotEmpty();
}

/// <summary>Kitchen.Plans.Approve. D-KIT-21/R4: Approved-only. Generates a Draft
/// <c>ProductionOrder</c> for every plan line that has no live (non-Cancelled) order yet - K1's
/// own partial unique index on <c>ProductionOrders(PlanLineId) WHERE PlanLineId IS NOT NULL AND
/// Status &lt;&gt; Cancelled</c> is what "live" means here, so cancelling a generated order frees
/// its own line for a later regeneration without this handler needing its own duplicate-tracking
/// logic. `409 Plan.NothingToGenerate` when every line already has one.</summary>
internal sealed class GenerateProductionOrdersHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<GenerateProductionOrdersCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(GenerateProductionOrdersCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(scope.Error);
        }

        // FIX-1 (A8): generating orders creates documents - the kitchen needs an Active season (E3).
        Result season = await SeasonGuard.RequireActiveAsync(db, plan.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(season.Error);
        }

        if (plan.Status != ProductionPlanStatus.Approved)
        {
            return Result.Failure<IReadOnlyList<Guid>>(PlanErrors.NotApproved);
        }

        List<ProductionPlanLine> lines = await db.ProductionPlanLines.Where(l => l.PlanId == plan.Id).ToListAsync(ct);
        Guid[] lineIds = [.. lines.Select(l => l.Id)];

        Guid[] linesWithLiveOrders = await db.ProductionOrders
            .Where(o => o.PlanLineId != null && lineIds.Contains(o.PlanLineId!.Value) && o.Status != ProductionOrderStatus.Cancelled)
            .Select(o => o.PlanLineId!.Value)
            .ToArrayAsync(ct);

        List<ProductionPlanLine> toGenerate = [.. lines.Where(l => !linesWithLiveOrders.Contains(l.Id))];
        if (toGenerate.Count == 0)
        {
            return Result.Failure<IReadOnlyList<Guid>>(PlanErrors.NothingToGenerate);
        }

        // KW-A: the creation loop lives in PlanOrderFactory (shared with release), unchanged.
        Result<PlanOrderBatch> batch = await PlanOrderFactory.CreateAsync(db, plan, toGenerate, ct);
        if (batch.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(batch.Error);
        }

        db.ProductionOrders.AddRange(batch.Value!.Orders);
        db.ProductionOrderLines.AddRange(batch.Value.Lines);

        await db.SaveChangesAsync(ct);
        return Result.Success<IReadOnlyList<Guid>>([.. batch.Value.Orders.Select(o => o.Id)]);
    }
}
