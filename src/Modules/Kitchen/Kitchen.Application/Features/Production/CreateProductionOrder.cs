using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class CreateProductionOrderValidator : AbstractValidator<CreateProductionOrderCommand>
{
    public CreateProductionOrderValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.Servings).GreaterThan(0);
    }
}

/// <summary>Kitchen.Production.Create. Draft, with lines auto-generated from the meal's own active
/// recipe - D-KIT-14's own ceil rule: <c>PlannedQty = ceil(Servings / YieldServings) *
/// QuantityPerYield</c> per ingredient, matching whole-batch scaling (a recipe portioned for 10
/// servings making 25 always scales in units of the full 10-serving batch, never a fraction of
/// one). <c>ActualQty</c> starts equal to <c>PlannedQty</c> and stays editable while Draft.</summary>
internal sealed class CreateProductionOrderHandler(KitchenDbContext db, IKitchenContext kitchenContext, Suppliers.Contracts.ISupplierDirectory suppliers)
    : ICommandHandler<CreateProductionOrderCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateProductionOrderCommand command, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, command.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == command.MealId, ct);
        if (meal is null)
        {
            return Result.Failure<Guid>(ProductionErrors.MealNotFound);
        }

        if (!meal.IsActive)
        {
            return Result.Failure<Guid>(ProductionErrors.MealInactive);
        }

        List<RecipeIngredient> ingredients = await db.RecipeIngredients
            .Where(i => i.MealId == command.MealId && i.IsActive)
            .ToListAsync(ct);

        string number = await DocumentNumbering.NextAsync(db, "kpo_number_seq", "KPO", 6, ct);
        // KS-A2 (P2): the meal's sponsor unless the request overrides it (an active supplier or donor).
        if (command.SponsorSupplierId is not null && !await Meals.Sponsors.IsActiveAsync(suppliers, command.SponsorSupplierId, ct))
        {
            return Result.Failure<Guid>(MealErrors.SponsorNotFound);
        }

        Result<ProductionOrder> orderResult = ProductionOrder.Create(number, command.KitchenId, command.MealId, planLineId: null, command.Servings);
        if (orderResult.IsFailure)
        {
            return orderResult.Error;
        }

        ProductionOrder order = orderResult.Value!;
        order.SetSponsor(command.SponsorSupplierId ?? meal.SponsorSupplierId);
        db.ProductionOrders.Add(order);

        decimal scale = Math.Ceiling((decimal)command.Servings / meal.YieldServings);
        foreach (RecipeIngredient ingredient in ingredients)
        {
            decimal plannedQty = scale * ingredient.QuantityPerYield;
            Result<ProductionOrderLine> productionOrderLine1 = ProductionOrderLine.Create(order.Id, ingredient.ProductId, plannedQty).AddTo(db.ProductionOrderLines);
            if (productionOrderLine1.IsFailure)
            {
                return productionOrderLine1.Error;
            }

        }

        await db.SaveChangesAsync(ct);
        return Result.Success(order.Id);
    }
}
