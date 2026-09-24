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

internal sealed class AddProductionPlanLineValidator : AbstractValidator<AddProductionPlanLineCommand>
{
    public AddProductionPlanLineValidator()
    {
        RuleFor(c => c.PlanId).NotEmpty();
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.PlannedServings).GreaterThan(0);
    }
}

/// <summary>Kitchen.Plans.Update. Draft-only.</summary>
internal sealed class AddProductionPlanLineHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<AddProductionPlanLineCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddProductionPlanLineCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<Guid>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (plan.Status != ProductionPlanStatus.Draft)
        {
            return Result.Failure<Guid>(PlanErrors.NotDraft);
        }

        bool mealExists = await db.Meals.AnyAsync(m => m.Id == command.MealId, ct);
        if (!mealExists)
        {
            return Result.Failure<Guid>(PlanErrors.MealNotFound);
        }

        var line = ProductionPlanLine.Create(plan.Id, command.MealId, command.PlannedServings);
        db.ProductionPlanLines.Add(line);

        plan.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success(line.Id);
    }
}
