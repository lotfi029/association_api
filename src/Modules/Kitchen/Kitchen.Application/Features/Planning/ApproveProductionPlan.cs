using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class ApproveProductionPlanValidator : AbstractValidator<ApproveProductionPlanCommand>
{
    public ApproveProductionPlanValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Plans.Approve. Draft-only.</summary>
internal sealed class ApproveProductionPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<ApproveProductionPlanCommand>
{
    public async Task<Result> HandleAsync(ApproveProductionPlanCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (plan is null)
        {
            return Result.Failure(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (plan.Status != ProductionPlanStatus.Draft)
        {
            return Result.Failure(PlanErrors.NotDraft);
        }

        // RV4 (KIT-L6): KW K4.2 - approve has "at least one line" (release already refused an empty plan). An empty
        // Approved plan only blocked the season close (ApprovedPlan) until someone closed it by hand.
        if (!await db.ProductionPlanLines.AnyAsync(l => l.PlanId == plan.Id, ct))
        {
            return Result.Failure(PlanErrors.NoLines);
        }

        plan.Approve();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
