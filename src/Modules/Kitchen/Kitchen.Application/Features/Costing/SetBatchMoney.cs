using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Costing;

internal sealed class SetBatchMoneyValidator : AbstractValidator<SetBatchMoneyCommand>
{
    private const decimal MaxBatchMoney = 10_000_000m;

    public SetBatchMoneyValidator()
    {
        RuleFor(c => c.OrderId).NotEmpty();
        RuleFor(c => c.Amount).GreaterThanOrEqualTo(0).When(c => c.Amount is not null).WithMessage("تكلفة الدفعة لا يمكن أن تكون سالبة.");
        // FIX-6 (n4): the column is numeric(18,2) - more than 2 decimals, or an amount past the cap, is a 400, never a
        // silent rounding or an overflow 500.
        RuleFor(c => c.Amount).PrecisionScale(18, 2, true).When(c => c.Amount is not null).WithMessage("تكلفة الدفعة لا تتجاوز منزلتين عشريتين.");
        RuleFor(c => c.Amount).LessThanOrEqualTo(MaxBatchMoney).When(c => c.Amount is not null).WithMessage("تكلفة الدفعة لا تتجاوز 10,000,000.");
        RuleFor(c => c.Note).NotEmpty().When(c => c.Amount is not null).WithMessage("اكتب سبب تعديل تكلفة الدفعة.");
        RuleFor(c => c.Note).MaximumLength(500).WithMessage("السبب لا يتجاوز 500 حرف.");
    }
}

/// <summary>
/// Kitchen.Costing.Manage. FIX-5 (§3): sets (or, with a null amount, clears) the batch money override, then returns the
/// recomputed meal cost. Kitchen writable scope first (404 out of scope, 409 <c>Kitchen.Inactive</c>); a Cancelled order →
/// 409 <c>Costing.OrderCancelled</c>; an order whose season is Closed → 409 <c>Costing.SeasonClosed</c> (its frozen R2 must
/// stay consistent). The override never touches <c>TotalCost</c> or the meal batch's <c>UnitCost</c> (V3); the audit
/// interceptor records who changed it and when (<see cref="ProductionOrder"/> is <c>IAuditable</c>).
/// </summary>
internal sealed class SetBatchMoneyHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IIngredientValueSource values, IUnitCostEstimator estimator,
    IProductDirectory products, IEmployeeDirectory employees, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SetBatchMoneyCommand, MealCost>
{
    public async Task<Result<MealCost>> HandleAsync(SetBatchMoneyCommand command, CancellationToken ct = default)
    {
        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == command.OrderId, ct);
        if (order is null)
        {
            return Result.Failure<MealCost>(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<MealCost>(scope.Error);
        }

        if (order.Status == ProductionOrderStatus.Cancelled)
        {
            return Result.Failure<MealCost>(CostingErrors.OrderCancelled);
        }

        if (order.SeasonId is { } seasonId
            && await db.Seasons.ApplyKitchenScope(kitchenContext).AnyAsync(s => s.Id == seasonId && s.Status == SeasonStatus.Closed, ct))
        {
            return Result.Failure<MealCost>(CostingErrors.SeasonClosed);
        }

        Result setBatchMoneyOverrideResult = order.SetBatchMoneyOverride(command.Amount, command.Note, Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime);
        if (setBatchMoneyOverrideResult.IsFailure)
        {
            return setBatchMoneyOverrideResult.Error;
        }

        await db.SaveChangesAsync(ct);

        return await new BatchMealCostCalculator(db, kitchenContext, values, estimator, products, employees, timeProvider)
            .ComputeAsync(order.Id, ct);
    }
}
