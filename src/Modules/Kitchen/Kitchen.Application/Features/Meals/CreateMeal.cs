using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Meals;

internal sealed class CreateMealValidator : AbstractValidator<CreateMealCommand>
{
    public CreateMealValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.YieldServings).GreaterThan(0);
        RuleFor(c => c.ShelfLifeHours).GreaterThan(0);
    }
}

/// <summary>Kitchen.Meals.Create. K3: server-generated <c>MEAL_0001</c> numbering via
/// <c>DocumentNumbering</c>, matching Inventory's own SKU precedent.</summary>
internal sealed class CreateMealHandler(KitchenDbContext db, ISupplierDirectory suppliers) : ICommandHandler<CreateMealCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealCommand command, CancellationToken ct = default)
    {
        // KS-A2 (P1): an existing, active supplier or donor.
        if (!await Sponsors.IsActiveAsync(suppliers, command.SponsorSupplierId, ct))
        {
            return Result.Failure<Guid>(MealErrors.SponsorNotFound);
        }

        string code = await DocumentNumbering.NextAsync(db, "meal_code_seq", "MEAL", 4, ct);
        Result<Meal> mealResult = Meal.Create(code, command.NameAr, command.YieldServings, command.ShelfLifeHours);
        if (mealResult.IsFailure)
        {
            return mealResult.Error;
        }

        Meal meal = mealResult.Value!;
        meal.SetSponsor(command.SponsorSupplierId);

        db.Meals.Add(meal);
        await db.SaveChangesAsync(ct);
        return Result.Success(meal.Id);
    }
}
