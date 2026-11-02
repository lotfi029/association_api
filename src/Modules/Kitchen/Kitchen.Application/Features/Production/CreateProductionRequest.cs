using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Meals;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Production;

internal sealed class CreateProductionRequestValidator : AbstractValidator<CreateProductionRequestCommand>
{
    public CreateProductionRequestValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.Servings).GreaterThan(0).WithMessage("عدد الوجبات يجب أن يكون أكبر من صفر.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>
/// Kitchen.Production.Create + the kitchen scope guard (writable). KS-A2 (P12): one kit transaction
/// (<c>DomainEventDispatchDecorator</c>'s own) - a one-line plan (<c>Origin = QuickRequest</c>, dated
/// the production date) is created and released through <see cref="PlanReleaseService"/>, the same
/// step a plan's release runs (no second pipeline): Ready, AwaitingMaterials on a submitted request, or
/// AwaitingPurchase with a PO requested (P13, source <c>KitchenMealCheck</c>). A sponsor given here
/// overrides the meal's default on the created order. <c>Notes</c> is validated but not stored - neither
/// the plan nor the order has a notes column (recorded in PROGRESS).
/// </summary>
internal sealed class CreateProductionRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
    IWarehouseDirectory warehouses, ISupplierDirectory suppliers, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : ICommandHandler<CreateProductionRequestCommand, ProductionRequestResult>
{
    public async Task<Result<ProductionRequestResult>> HandleAsync(CreateProductionRequestCommand command, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionRequestResult>(scope.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, command.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<ProductionRequestResult>(season.Error);
        }

        Meal? meal = await db.Meals.FirstOrDefaultAsync(m => m.Id == command.MealId, ct);
        if (meal is null)
        {
            return Result.Failure<ProductionRequestResult>(MealErrors.NotFound);
        }

        if (!meal.IsActive)
        {
            return Result.Failure<ProductionRequestResult>(ProductionErrors.MealInactive);
        }

        if (!await Sponsors.IsActiveAsync(suppliers, command.SponsorSupplierId, ct))
        {
            return Result.Failure<ProductionRequestResult>(MealErrors.SponsorNotFound);
        }

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, command.KitchenId, ct);
        string number = await DocumentNumbering.NextAsync(db, "kpl_number_seq", "KPL", 6, ct);
        Result<ProductionPlan> planResult = ProductionPlan.Create(number, command.KitchenId, command.ProductionDate);
        if (planResult.IsFailure)
        {
            return planResult.Error;
        }

        ProductionPlan plan = planResult.Value!;
        plan.MarkQuickRequest();
        db.ProductionPlans.Add(plan);
        Result<ProductionPlanLine> productionPlanLine1 = ProductionPlanLine.Create(plan.Id, meal.Id, command.Servings).AddTo(db.ProductionPlanLines);
        if (productionPlanLine1.IsFailure)
        {
            return productionPlanLine1.Error;
        }

        await db.SaveChangesAsync(ct);

        var service = new PlanReleaseService(db, kitchenContext, stores, products, warehouses, purchaseOrders, timeProvider);
        Result<ReleaseOutcome> released = await service.ReleaseAsync(plan, command.StoreWarehouseId, PurchaseSources.KitchenMealCheck, ct);
        if (released.IsFailure)
        {
            return Result.Failure<ProductionRequestResult>(released.Error);
        }

        ReleaseOutcome outcome = released.Value!;
        ProductionOrder order = outcome.Orders[0];
        if (command.SponsorSupplierId is not null)
        {
            order.SetSponsor(command.SponsorSupplierId);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success(new ProductionRequestResult(
            plan.Id, plan.Number, order.Id, order.Number, order.Status.ToString(), outcome.Request?.Id, outcome.Request?.Number,
            outcome.PurchaseOrderId, null, outcome.Lines));
    }
}
