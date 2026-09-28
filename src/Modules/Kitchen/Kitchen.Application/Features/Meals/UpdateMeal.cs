using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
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
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.YieldServings).GreaterThan(0);
        RuleFor(c => c.ShelfLifeHours).GreaterThan(0);
    }
}

/// <summary>Kitchen.Meals.Update.</summary>
internal sealed class UpdateMealHandler(
    KitchenDbContext db, Suppliers.Contracts.ISupplierDirectory suppliers, IProductDirectory productDirectory, IUnitCostEstimator estimator,
    TimeProvider timeProvider) : ICommandHandler<UpdateMealCommand>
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

        meal.Update(command.NameAr, command.NameEn, command.YieldServings, command.ShelfLifeHours);
        meal.SetSponsor(command.SponsorSupplierId);

        await db.SaveChangesAsync(ct);

        // MC-A1 (M3): the yield may have changed - snapshot the meal's standard cost.
        await Costing.CostingSnapshots.ForMealsAsync(db, estimator, productDirectory, timeProvider, [meal.Id], ct);
        return Result.Success();
    }
}
