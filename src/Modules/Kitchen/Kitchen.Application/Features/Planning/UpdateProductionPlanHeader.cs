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

internal sealed class UpdateProductionPlanHeaderValidator : AbstractValidator<UpdateProductionPlanHeaderCommand>
{
    public UpdateProductionPlanHeaderValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Plans.Update. Draft-only, matching the entity's own doc comment ("only a Draft
/// plan can be edited").</summary>
internal sealed class UpdateProductionPlanHeaderHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<UpdateProductionPlanHeaderCommand>
{
    public async Task<Result> HandleAsync(UpdateProductionPlanHeaderCommand command, CancellationToken ct = default)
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

        plan.UpdateHeader(command.PlanDate);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
