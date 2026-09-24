using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class CreateMealValidator : AbstractValidator<CreateMealCommand>
{
    public CreateMealValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.YieldServings).GreaterThan(0);
        RuleFor(c => c.ShelfLifeHours).GreaterThan(0);
    }
}

/// <summary>Kitchen.Meals.Create. K3: server-generated <c>MEAL_0001</c> numbering via
/// <c>DocumentNumbering</c>, matching Inventory's own SKU precedent.</summary>
internal sealed class CreateMealHandler(KitchenDbContext db) : ICommandHandler<CreateMealCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealCommand command, CancellationToken ct = default)
    {
        string code = await DocumentNumbering.NextAsync(db, "meal_code_seq", "MEAL", 4, ct);
        var meal = Meal.Create(code, command.NameAr, command.NameEn, command.YieldServings, command.ShelfLifeHours);

        db.Meals.Add(meal);
        await db.SaveChangesAsync(ct);
        return Result.Success(meal.Id);
    }
}
