using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class UpdateMealValidator : AbstractValidator<UpdateMealCommand>
{
    public UpdateMealValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.YieldServings).GreaterThan(0);
        RuleFor(c => c.ShelfLifeHours).GreaterThan(0);
    }
}

/// <summary>Kitchen.Meals.Update.</summary>
internal sealed class UpdateMealHandler(
    KitchenDbContext db, Suppliers.Contracts.ISupplierDirectory suppliers) : ICommandHandler<UpdateMealCommand>
{
    public async Task<Result> HandleAsync(UpdateMealCommand command, CancellationToken ct = default)
    {
        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == command.Id, ct);
        if (meal is null)
        {
            return Result.Failure(MealErrors.NotFound);
        }

        // KS-A2 (P1): an existing, active supplier or donor (checked only when it changes).
        if (command.SponsorSupplierId != meal.SponsorSupplierId && !await Sponsors.IsActiveAsync(suppliers, command.SponsorSupplierId, ct))
        {
            return Result.Failure(MealErrors.SponsorNotFound);
        }

        Result updateResult = meal.Update(command.NameAr, command.YieldServings, command.ShelfLifeHours);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        meal.SetSponsor(command.SponsorSupplierId);

        await db.SaveChangesAsync(ct);

        return Result.Success();
    }
}
