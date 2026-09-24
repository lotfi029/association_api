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

internal sealed class CloseProductionPlanValidator : AbstractValidator<CloseProductionPlanCommand>
{
    public CloseProductionPlanValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Plans.Approve (the entity's own doc comment: "Close is manual, gated on
/// Kitchen.Plans.Approve" - there is no separate Close permission). Approved-only.</summary>
internal sealed class CloseProductionPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<CloseProductionPlanCommand>
{
    public async Task<Result> HandleAsync(CloseProductionPlanCommand command, CancellationToken ct = default)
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

        if (plan.Status != ProductionPlanStatus.Approved)
        {
            return Result.Failure(PlanErrors.NotApproved);
        }

        plan.Close();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
