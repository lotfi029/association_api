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

internal sealed class PreviewProductionExtraValidator : AbstractValidator<PreviewProductionExtraQuery>
{
    public PreviewProductionExtraValidator()
    {
        RuleFor(q => q.ProductionOrderId).NotEmpty().WithMessage("اختر الوجبة (أمر الإنتاج).");
        RuleFor(q => q.ProductId).NotEmpty().WithMessage("اختر المادة.");
        RuleFor(q => q.Quantity).GreaterThan(0).WithMessage("الكمية يجب أن تكون أكبر من صفر.")
            .PrecisionScale(18, 3, true).WithMessage("الكمية بحد أقصى ثلاث خانات عشرية.")
            .LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية كبيرة جدًا.");
        RuleFor(q => q.Charge).Must(ExtraInput.ChargeValid).WithMessage("طريقة التحميل غير صحيحة.");
    }
}

/// <summary>KX (plan §3.1): the preview - a query, so no transaction and no lock (exec review note); the figures are
/// recomputed at create and at approval. Read scope: the caller's kitchens.</summary>
internal sealed class PreviewProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IKitchenStoreStockReader stores, IIngredientValueSource values,
    IKitchenExtraSettingsReader settings, IPurchaseOrderDirectory purchaseOrders, IProductDirectory products, TimeProvider timeProvider)
    : IQueryHandler<PreviewProductionExtraQuery, ProductionExtraPreview>
{
    public async Task<Result<ProductionExtraPreview>> HandleAsync(PreviewProductionExtraQuery query, CancellationToken ct = default)
    {
        ProductionOrder? order = await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == query.ProductionOrderId, ct);
        if (order is null)
        {
            return Result.Failure<ProductionExtraPreview>(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionExtraPreview>(scope.Error);
        }

        ProductionPlan? plan = order.PlanLineId is { } planLineId
            ? await db.ProductionPlanLines.Where(l => l.Id == planLineId).Join(db.ProductionPlans, l => l.PlanId, p => p.Id, (l, p) => p)
                .AsNoTracking().FirstOrDefaultAsync(ct)
            : null;
        if (query.PlanId is { } planId && plan?.Id != planId)
        {
            return Result.Failure<ProductionExtraPreview>(ExtraErrors.MealNotInProduction);
        }

        ProductRef? product = (await products.GetAsync([query.ProductId], ct)).FirstOrDefault();
        if (product is null || !product.IsActive)
        {
            return Result.Failure<ProductionExtraPreview>(ExtraErrors.ProductInactive);
        }

        if (product is { HasUnit: false })
        {
            return Result.Failure<ProductionExtraPreview>(MealErrors.ProductDefaultUnitMissing);
        }

        var calculator = new ExtraCalculator(db, kitchenContext, currentUser, stores, values, settings, purchaseOrders, timeProvider);
        ExtraEstimate estimate = await calculator.EstimateAsync(order, plan, query.ProductId, query.Quantity, null, ct);
        string mealName = (await calculator.MealAsync(order.MealId, ct))?.NameAr ?? string.Empty;
        ExtraCharge charge = ExtraInput.ChargeOrDefault(query.Charge, null);
        decimal? perMeal = estimate.Value is { } value
            ? charge == ExtraCharge.KitchenOverhead ? 0 : Math.Round(value / order.Servings, 4)
            : null;

        return Result.Success(new ProductionExtraPreview(
            new ExtraMealRef(order.Id, order.MealId, mealName, order.Servings), estimate.Kind.ToString(), product.UnitNameAr, product.AllowsFractions,
            estimate.FromKitchen, estimate.FromStore, estimate.ToPurchase, estimate.UnitValue, estimate.Value, perMeal,
            estimate.ApprovalRequired, estimate.ApprovalReason, estimate.Limits.ApprovalLimit, estimate.Limits.ApprovalPercent,
            estimate.PlannedMaterialCost, estimate.Warnings));
    }
}
