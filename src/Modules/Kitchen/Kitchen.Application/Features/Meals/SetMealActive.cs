using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class SetMealActiveValidator : AbstractValidator<SetMealActiveCommand>
{
    public SetMealActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Meals.ChangeStatus.</summary>
internal sealed class SetMealActiveHandler(KitchenDbContext db) : ICommandHandler<SetMealActiveCommand>
{
    public async Task<Result> HandleAsync(SetMealActiveCommand command, CancellationToken ct = default)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == command.Id, ct);
        if (meal is null)
        {
            return Result.Failure(MealErrors.NotFound);
        }

        if (command.IsActive)
        {
            meal.Activate();
        }
        else
        {
            meal.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
