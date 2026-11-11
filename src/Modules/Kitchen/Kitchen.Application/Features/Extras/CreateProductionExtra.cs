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

internal sealed class CreateProductionExtraValidator : AbstractValidator<CreateProductionExtraCommand>
{
    public CreateProductionExtraValidator()
    {
        RuleFor(c => c.ProductionOrderId).NotEmpty().WithMessage("اختر الوجبة (أمر الإنتاج).");
        RuleFor(c => c.ProductId).NotEmpty().WithMessage("اختر المادة.");
        RuleFor(c => c.Quantity).GreaterThan(0).WithMessage("الكمية يجب أن تكون أكبر من صفر.")
            .PrecisionScale(18, 3, true).WithMessage("الكمية بحد أقصى ثلاث خانات عشرية.")
            .LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية كبيرة جدًا.");
        RuleFor(c => c.Charge).Must(ExtraInput.ChargeValid).WithMessage("طريقة التحميل غير صحيحة.");
    }
}

/// <summary>
/// KX (plan §3.2): create an extra on one open production order. Order of checks: the reason and its text (400,
/// <c>Extra.ReasonRequired</c>/<c>Extra.ReasonTextRequired</c>) → the order's kitchen scope (404; an inactive kitchen 409)
/// → <c>KitchenReadinessLock</c> (the first write, before any save - the lock rule) → state (409: R6's plan check, the
/// order open, an Active season, the product active and its fractions). Then the split and value are recomputed under the
/// lock (<see cref="ExtraCalculator"/>), the <c>KXR_</c> number taken, and the extra saved: <b>Approved</b> by the system
/// when no approval is needed (X-D2 - §3.4 applied in the same transaction, <see cref="ExtraApplication"/>), otherwise
/// <b>PendingApproval</b> with nothing reserved.
/// </summary>
internal sealed class CreateProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, IKitchenStoreStockReader stores, IIngredientValueSource values,
    IKitchenExtraSettingsReader settings, IPurchaseOrderDirectory purchaseOrders, IProductDirectory products, IWarehouseDirectory warehouses,
    TimeProvider timeProvider)
    : ICommandHandler<CreateProductionExtraCommand, ProductionExtraCreated>
{
    public async Task<Result<ProductionExtraCreated>> HandleAsync(CreateProductionExtraCommand command, CancellationToken ct = default)
    {
        Result<(ExtraReason Reason, string Text, ExtraCharge Charge)> input = ExtraInput.Read(command.ReasonCategory, command.ReasonText, command.Charge);
        if (input.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(input.Error);
        }

        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == command.ProductionOrderId, ct);
        if (order is null)
        {
            return Result.Failure<ProductionExtraCreated>(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(scope.Error);
        }

        await KitchenReadinessLock.AcquireAsync(db, order.KitchenId, ct);

        // KXF-2 (M1): the order read above can be stale - a Produce or a Cancel that held the readiness lock may have
        // committed in between. Re-read it now, under the lock, and decide IsOpen and the R6 plan check on the fresh copy.
        await db.Entry(order).ReloadAsync(ct);

        ProductionPlan? plan = order.PlanLineId is { } planLineId
            ? await db.ProductionPlanLines.Where(l => l.Id == planLineId).Join(db.ProductionPlans, l => l.PlanId, p => p.Id, (l, p) => p).FirstOrDefaultAsync(ct)
            : null;
        // R6: from the plan page the meal must be one of THAT plan's open orders (the lookup offers only those).
        if (command.PlanId is { } planId && (plan?.Id != planId || order.Status == ProductionOrderStatus.Cancelled))
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.MealNotInProduction);
        }

        if (!order.IsOpen)
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.OrderNotOpen);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, order.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<ProductionExtraCreated>(season.Error);
        }

        ProductRef? product = (await products.GetAsync([command.ProductId], ct)).FirstOrDefault();
        if (product is null || !product.IsActive)
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.ProductInactive);
        }

        if (product is { HasUnit: false })
        {
            return Result.Failure<ProductionExtraCreated>(MealErrors.ProductDefaultUnitMissing);
        }

        if (!product.AllowsFractions && command.Quantity != decimal.Truncate(command.Quantity))
        {
            return Result.Failure<ProductionExtraCreated>(ExtraErrors.FractionNotAllowed);
        }

        var calculator = new ExtraCalculator(db, kitchenContext, currentUser, stores, values, settings, purchaseOrders, timeProvider);
        ExtraEstimate estimate = await calculator.EstimateAsync(order, plan, command.ProductId, command.Quantity, null, ct);

        string number = await DocumentNumbering.NextAsync(db, "kxr_number_seq", "KXR", 6, ct);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        Result<ProductionExtra> extraResult = ProductionExtra.Create(
            number, order.KitchenId, plan?.Id, order.Id, order.MealId, command.ProductId, estimate.Kind, command.Quantity,
            input.Value.Reason, input.Value.Text, input.Value.Charge, Guid.Parse(currentUser.UserId!), now);
        if (extraResult.IsFailure)
        {
            return extraResult.Error;
        }

        ProductionExtra extra = extraResult.Value!;
        Result setSplitResult = extra.SetSplit(estimate.FromKitchen, estimate.FromStore, estimate.ToPurchase, estimate.UnitValue, estimate.Value, estimate.ApprovalRequired);
        if (setSplitResult.IsFailure)
        {
            return setSplitResult.Error;
        }

        db.ProductionExtras.Add(extra);

        if (!estimate.ApprovalRequired)
        {
            extra.ApproveWithinLimit(now);
            Result applied = await new ExtraApplication(db, stores, warehouses, timeProvider).ApplyAsync(extra, order, plan, command.StoreWarehouseId, ct);
            if (applied.IsFailure)
            {
                return Result.Failure<ProductionExtraCreated>(applied.Error);
            }
        }

        await db.SaveChangesAsync(ct);
        if (extra.Status == ExtraStatus.Approved)
        {
            await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, order.KitchenId, OrganizationCalendar.Today(timeProvider), ct);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success(new ProductionExtraCreated(extra.Id, extra.Number, extra.Status.ToString()));
    }
}
