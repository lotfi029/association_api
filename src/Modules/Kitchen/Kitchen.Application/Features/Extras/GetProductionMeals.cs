using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Hr.Contracts;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

internal sealed class GetProductionMealsValidator : AbstractValidator<GetProductionMealsQuery>
{
    public GetProductionMealsValidator() =>
        RuleFor(q => q).Must(q => q.PlanId.HasValue != q.ProductionOrderId.HasValue).WithMessage("حدد الخطة أو أمر الإنتاج (واحدًا فقط).");
}

/// <summary>KX (FR-017.2a): the meals of the current production - the plan's OPEN orders (or the one open order), one per
/// meal line. One meal → the web pre-selects it; several → the user must choose.</summary>
internal sealed class GetProductionMealsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionMealsQuery, IReadOnlyList<ProductionMealItem>>
{
    public async Task<Result<IReadOnlyList<ProductionMealItem>>> HandleAsync(GetProductionMealsQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionOrder> orders = db.ProductionOrders.AsNoTracking().ApplyKitchenScope(kitchenContext)
            .Where(o => o.Status != ProductionOrderStatus.Produced && o.Status != ProductionOrderStatus.Cancelled);
        orders = query.ProductionOrderId is { } orderId
            ? orders.Where(o => o.Id == orderId)
            : orders.Where(o => o.PlanLineId != null && db.ProductionPlanLines.Any(l => l.Id == o.PlanLineId && l.PlanId == query.PlanId));

        var rows = await orders.Join(db.Meals, o => o.MealId, m => m.Id, (o, m) => new { o.Id, o.Number, o.MealId, m.NameAr, o.Servings, o.Status })
            .OrderBy(x => x.Number).ThenBy(x => x.Id)
            .ToListAsync(ct);
        return Result.Success<IReadOnlyList<ProductionMealItem>>(
            [.. rows.Select(r => new ProductionMealItem(r.Id, r.Number, r.MealId, r.NameAr, r.Servings, r.Status.ToString()))]);
    }
}
