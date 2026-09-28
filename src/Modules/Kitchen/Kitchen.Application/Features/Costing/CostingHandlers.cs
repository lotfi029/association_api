using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Planning;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Domain.Costing;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Application.Features.Costing;

// ---------- the price list (M1) ----------

/// <summary>Kitchen.Costing.View. MC-A1: per product - the price effective today and the whole history - for every
/// product with a price row or used in an active recipe (so «بلا سعر» can be filtered). FIX-2 (B12): "an active recipe"
/// includes the recipe of an inactive meal that a Draft or Sent donation quote uses (quote-only meals are inactive by
/// design, MC C1).</summary>
internal sealed class GetIngredientPricesHandler(KitchenDbContext db, IProductDirectory products, TimeProvider timeProvider)
    : IQueryHandler<GetIngredientPricesQuery, IReadOnlyList<ProductPriceSummary>>
{
    public async Task<Result<IReadOnlyList<ProductPriceSummary>>> HandleAsync(GetIngredientPricesQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        List<IngredientPrice> rows = await db.IngredientPrices.AsNoTracking()
            .Where(p => query.ProductId == null || p.ProductId == query.ProductId)
            .ToListAsync(ct);
        IQueryable<Guid> quotedMeals = db.DonationQuotes.Where(q => q.Status == QuoteStatus.Draft || q.Status == QuoteStatus.Sent).Select(q => q.MealId);
        List<Guid> used = await db.RecipeIngredients.AsNoTracking()
            .Where(i => i.IsActive && (query.ProductId == null || i.ProductId == query.ProductId))
            .Join(db.Meals.Where(m => m.IsActive || quotedMeals.Contains(m.Id)), i => i.MealId, m => m.Id, (i, m) => i.ProductId)
            .Distinct().ToListAsync(ct);
        Guid[] productIds = [.. rows.Select(r => r.ProductId).Union(used).Distinct()];
        Dictionary<Guid, ProductRef> refs = productIds.Length == 0 ? [] : (await products.GetAsync(productIds, ct)).ToDictionary(p => p.Id);

        List<ProductPriceSummary> list = [.. productIds.Select(p =>
        {
            List<IngredientPrice> history = [.. rows.Where(r => r.ProductId == p).OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.CreatedAtUtc)];
            IngredientPrice? current = history.FirstOrDefault(r => r.IsActive && r.KitchenId == null && r.EffectiveFrom <= today);
            return new ProductPriceSummary(
                p, refs.GetValueOrDefault(p)?.NameAr ?? string.Empty, refs.GetValueOrDefault(p)?.UnitNameAr, current?.UnitPrice, current?.EffectiveFrom,
                [.. history.Select(r => new IngredientPriceItem(r.Id, r.ProductId, r.UnitPrice, r.EffectiveFrom, r.Notes, r.IsActive, r.CreatedAtUtc))]);
        })
        .Where(s => !query.UnpricedOnly || s.CurrentPrice is null)
        .OrderBy(s => s.ProductNameAr, StringComparer.Ordinal)];
        return Result.Success<IReadOnlyList<ProductPriceSummary>>(list);
    }
}

internal sealed class AddIngredientPriceValidator : AbstractValidator<AddIngredientPriceCommand>
{
    public AddIngredientPriceValidator()
    {
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Kitchen.Costing.Manage. MC-A1 (M1): a new price row from its effective date; a negative price → 400
/// <c>Costing.PriceInvalid</c>; the product must exist. Then a standard-cost snapshot for every meal using it (M3).</summary>
internal sealed class AddIngredientPriceHandler(
    KitchenDbContext db, IProductDirectory products, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : ICommandHandler<AddIngredientPriceCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddIngredientPriceCommand command, CancellationToken ct = default)
    {
        if (command.UnitPrice < 0)
        {
            return Result.Failure<Guid>(CostingErrors.PriceInvalid);
        }

        if ((await products.GetAsync([command.ProductId], ct)).Count == 0)
        {
            return Result.Failure<Guid>(MealErrors.ProductNotFound);
        }

        // FIX-2 (B7): one active price per (product, kitchen, date) - the pre-check, and the unique index as the backstop.
        if (await db.IngredientPrices.AnyAsync(p => p.IsActive && p.ProductId == command.ProductId && p.KitchenId == null && p.EffectiveFrom == command.EffectiveFrom, ct))
        {
            return Result.Failure<Guid>(CostingErrors.PriceDuplicate);
        }

        var price = IngredientPrice.Create(command.ProductId, command.UnitPrice, command.EffectiveFrom, command.Notes?.Trim());
        db.IngredientPrices.Add(price);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg && pg.ConstraintName == "UX_IngredientPrices_Active")
        {
            return Result.Failure<Guid>(CostingErrors.PriceDuplicate);
        }

        await CostingSnapshots.ForProductsAsync(db, estimator, products, timeProvider, [command.ProductId], ct);
        return Result.Success(price.Id);
    }
}

internal sealed class UpdateIngredientPriceValidator : AbstractValidator<UpdateIngredientPriceCommand>
{
    public UpdateIngredientPriceValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Kitchen.Costing.Manage. FIX-2 (B7): only the notes and the active flag change (a correction is a new row -
/// history is never rewritten): a different <c>UnitPrice</c> or <c>EffectiveFrom</c> → 400 <c>Costing.PriceImmutable</c>;
/// reactivating into a duplicate → 409 <c>Costing.PriceDuplicate</c>. Nothing is deleted. Snapshots follow.</summary>
internal sealed class UpdateIngredientPriceHandler(
    KitchenDbContext db, IProductDirectory products, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : ICommandHandler<UpdateIngredientPriceCommand>
{
    public async Task<Result> HandleAsync(UpdateIngredientPriceCommand command, CancellationToken ct = default)
    {
        IngredientPrice? price = await db.IngredientPrices.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (price is null)
        {
            return Result.Failure(CostingErrors.PriceNotFound);
        }

        if (command.UnitPrice is { } unitPrice && unitPrice != price.UnitPrice || command.EffectiveFrom is { } effectiveFrom && effectiveFrom != price.EffectiveFrom)
        {
            return Result.Failure(CostingErrors.PriceImmutable);
        }

        if (command.IsActive && !price.IsActive && await db.IngredientPrices.AnyAsync(p =>
            p.Id != price.Id && p.IsActive && p.ProductId == price.ProductId && p.KitchenId == price.KitchenId && p.EffectiveFrom == price.EffectiveFrom, ct))
        {
            return Result.Failure(CostingErrors.PriceDuplicate);
        }

        price.Update(price.UnitPrice, price.EffectiveFrom, command.Notes?.Trim());
        price.ChangeActive(command.IsActive);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg && pg.ConstraintName == "UX_IngredientPrices_Active")
        {
            return Result.Failure(CostingErrors.PriceDuplicate);
        }

        await CostingSnapshots.ForProductsAsync(db, estimator, products, timeProvider, [price.ProductId], ct);
        return Result.Success();
    }
}

// ---------- meal extras (M2) ----------

internal sealed class GetMealCostExtrasHandler(KitchenDbContext db) : IQueryHandler<GetMealCostExtrasQuery, IReadOnlyList<MealCostExtraItem>>
{
    public async Task<Result<IReadOnlyList<MealCostExtraItem>>> HandleAsync(GetMealCostExtrasQuery query, CancellationToken ct = default)
    {
        if (!await db.Meals.AnyAsync(m => m.Id == query.MealId, ct))
        {
            return Result.Failure<IReadOnlyList<MealCostExtraItem>>(MealErrors.NotFound);
        }

        List<MealCostExtra> rows = await db.MealCostExtras.AsNoTracking().Where(e => e.MealId == query.MealId).OrderBy(e => e.CreatedAtUtc).ToListAsync(ct);
        return Result.Success<IReadOnlyList<MealCostExtraItem>>([.. rows.Select(e => new MealCostExtraItem(e.Id, e.MealId, e.NameAr, e.Basis.ToString(), e.Amount, e.IsActive))]);
    }
}

internal sealed class AddMealCostExtraValidator : AbstractValidator<AddMealCostExtraCommand>
{
    public AddMealCostExtraValidator()
    {
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم البند مطلوب.").MaximumLength(150);
        RuleFor(c => c.Basis).Must(b => EnumInput.TryParseDefined<CostExtraBasis>(b, out _)).WithMessage("أساس البند غير صحيح (للوجبة أو للدفعة).");
    }
}

/// <summary>Kitchen.Costing.Manage. MC-A1 (M2): an extra per meal or per batch; a negative amount → 400
/// <c>Costing.PriceInvalid</c>. A standard-cost snapshot follows.</summary>
internal sealed class AddMealCostExtraHandler(KitchenDbContext db, IProductDirectory products, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : ICommandHandler<AddMealCostExtraCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddMealCostExtraCommand command, CancellationToken ct = default)
    {
        if (command.Amount < 0)
        {
            return Result.Failure<Guid>(CostingErrors.PriceInvalid);
        }

        if (!await db.Meals.AnyAsync(m => m.Id == command.MealId, ct))
        {
            return Result.Failure<Guid>(MealErrors.NotFound);
        }

        EnumInput.TryParseDefined(command.Basis, out CostExtraBasis basis);
        var extra = MealCostExtra.Create(command.MealId, command.NameAr.Trim(), basis, command.Amount);
        db.MealCostExtras.Add(extra);
        await db.SaveChangesAsync(ct);
        await CostingSnapshots.ForMealsAsync(db, estimator, products, timeProvider, [command.MealId], ct);
        return Result.Success(extra.Id);
    }
}

internal sealed class UpdateMealCostExtraValidator : AbstractValidator<UpdateMealCostExtraCommand>
{
    public UpdateMealCostExtraValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم البند مطلوب.").MaximumLength(150);
        RuleFor(c => c.Basis).Must(b => EnumInput.TryParseDefined<CostExtraBasis>(b, out _)).WithMessage("أساس البند غير صحيح (للوجبة أو للدفعة).");
    }
}

internal sealed class UpdateMealCostExtraHandler(KitchenDbContext db, IProductDirectory products, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : ICommandHandler<UpdateMealCostExtraCommand>
{
    public async Task<Result> HandleAsync(UpdateMealCostExtraCommand command, CancellationToken ct = default)
    {
        if (command.Amount < 0)
        {
            return Result.Failure(CostingErrors.PriceInvalid);
        }

        MealCostExtra? extra = await db.MealCostExtras.FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (extra is null)
        {
            return Result.Failure(CostingErrors.ExtraNotFound);
        }

        EnumInput.TryParseDefined(command.Basis, out CostExtraBasis basis);
        extra.Update(command.NameAr.Trim(), basis, command.Amount);
        await db.SaveChangesAsync(ct);
        await CostingSnapshots.ForMealsAsync(db, estimator, products, timeProvider, [extra.MealId], ct);
        return Result.Success();
    }
}

internal sealed class DeactivateMealCostExtraHandler(KitchenDbContext db, IProductDirectory products, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : ICommandHandler<DeactivateMealCostExtraCommand>
{
    public async Task<Result> HandleAsync(DeactivateMealCostExtraCommand command, CancellationToken ct = default)
    {
        MealCostExtra? extra = await db.MealCostExtras.FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (extra is null)
        {
            return Result.Failure(CostingErrors.ExtraNotFound);
        }

        extra.ChangeActive(false);
        await db.SaveChangesAsync(ct);
        await CostingSnapshots.ForMealsAsync(db, estimator, products, timeProvider, [extra.MealId], ct);
        return Result.Success();
    }
}

// ---------- the calculator and the list (§3.3) ----------

internal sealed class GetMealStandardCostValidator : AbstractValidator<GetMealStandardCostQuery>
{
    public GetMealStandardCostValidator()
    {
        RuleFor(q => q.MealId).NotEmpty();
        RuleFor(q => q.Servings).GreaterThan(0).WithMessage("عدد الوجبات يجب أن يكون أكبر من صفر.");
    }
}

/// <summary>Kitchen.Costing.View. MC-A1 (§3.2): per meal first, then N meals, then the batches cooked; <c>date</c>
/// defaults to today (Cairo) and picks the price effective then.</summary>
internal sealed class GetMealStandardCostHandler(KitchenDbContext db, IProductDirectory products, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : IQueryHandler<GetMealStandardCostQuery, MealStandardCostResult>
{
    public async Task<Result<MealStandardCostResult>> HandleAsync(GetMealStandardCostQuery query, CancellationToken ct = default)
    {
        var calculator = new MealCostCalculator(db, estimator, products);
        MealStandardCostResult? result = await calculator.StandardAsync(query.MealId, query.Servings, query.Date ?? OrganizationCalendar.Today(timeProvider), ct);
        return result is null ? Result.Failure<MealStandardCostResult>(MealErrors.NotFound) : Result.Success(result);
    }
}

/// <summary>Kitchen.Costing.View. MC-A1 (§3.3): every meal's standard cost today, per meal first and per batch, the
/// unpriced count, and when its last snapshot was written.</summary>
internal sealed class GetMealCostingHandler(KitchenDbContext db, IProductDirectory products, IUnitCostEstimator estimator, TimeProvider timeProvider)
    : IQueryHandler<GetMealCostingQuery, IReadOnlyList<MealCostingRow>>
{
    public async Task<Result<IReadOnlyList<MealCostingRow>>> HandleAsync(GetMealCostingQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        // FIX-2 (B12): the default list also shows an inactive meal a Draft or Sent donation quote uses.
        IQueryable<Guid> quotedMeals = db.DonationQuotes.Where(q => q.Status == QuoteStatus.Draft || q.Status == QuoteStatus.Sent).Select(q => q.MealId);
        List<Meal> meals = await db.Meals.AsNoTracking()
            .Where(m => query.IncludeInactive || m.IsActive || quotedMeals.Contains(m.Id))
            .OrderBy(m => m.Code).ToListAsync(ct);
        Dictionary<Guid, DateTime> lastSnapshot = await db.MealStandardCosts.AsNoTracking()
            .GroupBy(s => s.MealId).Select(g => new { g.Key, Last = g.Max(s => s.CreatedAtUtc) })
            .ToDictionaryAsync(x => x.Key, x => x.Last, ct);
        var calculator = new MealCostCalculator(db, estimator, products);
        List<MealCostingRow> rows = [];
        foreach (Meal meal in meals)
        {
            MealStandardCostResult standard = (await calculator.StandardAsync(meal.Id, 1, today, ct))!;
            rows.Add(new MealCostingRow(
                meal.Id, meal.Code, meal.NameAr, meal.IsActive, meal.YieldServings, standard.PerMeal.Total, standard.PerBatch.Total,
                standard.PerMeal.UnpricedCount, lastSnapshot.TryGetValue(meal.Id, out DateTime last) ? last : null));
        }

        return Result.Success<IReadOnlyList<MealCostingRow>>(rows);
    }
}

/// <summary>Kitchen.Costing.View. MC-A1 (M3): the meal's standard-cost snapshots, newest first.</summary>
internal sealed class GetMealStandardCostHistoryHandler(KitchenDbContext db)
    : IQueryHandler<GetMealStandardCostHistoryQuery, IReadOnlyList<MealStandardCostSnapshotItem>>
{
    public async Task<Result<IReadOnlyList<MealStandardCostSnapshotItem>>> HandleAsync(GetMealStandardCostHistoryQuery query, CancellationToken ct = default)
    {
        if (!await db.Meals.AnyAsync(m => m.Id == query.MealId, ct))
        {
            return Result.Failure<IReadOnlyList<MealStandardCostSnapshotItem>>(MealErrors.NotFound);
        }

        List<MealStandardCostSnapshotItem> rows = await db.MealStandardCosts.AsNoTracking()
            .Where(s => s.MealId == query.MealId)
            .OrderByDescending(s => s.CreatedAtUtc)
            .Select(s => new MealStandardCostSnapshotItem(s.Id, s.AsOfDate, s.PerMealCost, s.BatchCost, s.UnpricedCount, s.CreatedAtUtc))
            .ToListAsync(ct);
        return Result.Success<IReadOnlyList<MealStandardCostSnapshotItem>>(rows);
    }
}

// ---------- order extras (M4) ----------

/// <summary>Kitchen.Costing.View + the kitchen scope guard.</summary>
internal sealed class GetProductionOrderExtrasHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionOrderExtrasQuery, IReadOnlyList<ProductionOrderExtraItem>>
{
    public async Task<Result<IReadOnlyList<ProductionOrderExtraItem>>> HandleAsync(GetProductionOrderExtrasQuery query, CancellationToken ct = default)
    {
        if (!await db.ProductionOrders.ApplyKitchenScope(kitchenContext).AnyAsync(o => o.Id == query.OrderId, ct))
        {
            return Result.Failure<IReadOnlyList<ProductionOrderExtraItem>>(ProductionErrors.NotFound);
        }

        List<ProductionOrderExtraItem> rows = await db.ProductionOrderExtras.AsNoTracking()
            .Where(e => e.OrderId == query.OrderId).OrderBy(e => e.CreatedAtUtc)
            .Select(e => new ProductionOrderExtraItem(e.Id, e.OrderId, e.NameAr, e.Amount))
            .ToListAsync(ct);
        return Result.Success<IReadOnlyList<ProductionOrderExtraItem>>(rows);
    }
}

internal sealed class AddProductionOrderExtraValidator : AbstractValidator<AddProductionOrderExtraCommand>
{
    public AddProductionOrderExtraValidator()
    {
        RuleFor(c => c.OrderId).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم البند مطلوب.").MaximumLength(150);
    }
}

/// <summary>Kitchen.Costing.Manage + the kitchen writable guard. MC-A1 (M4): while the order is open or up to 7 days
/// after produce (else 409 <c>Costing.ExtrasLocked</c>).</summary>
internal sealed class AddProductionOrderExtraHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : ICommandHandler<AddProductionOrderExtraCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddProductionOrderExtraCommand command, CancellationToken ct = default)
    {
        if (command.Amount < 0)
        {
            return Result.Failure<Guid>(CostingErrors.PriceInvalid);
        }

        Result<ProductionOrder> order = await OrderExtrasRules.EditableOrderAsync(db, kitchenContext, timeProvider, command.OrderId, ct);
        if (order.IsFailure)
        {
            return Result.Failure<Guid>(order.Error);
        }

        var extra = ProductionOrderExtra.Create(command.OrderId, command.NameAr.Trim(), command.Amount);
        db.ProductionOrderExtras.Add(extra);
        await db.SaveChangesAsync(ct);
        return Result.Success(extra.Id);
    }
}

internal sealed class UpdateProductionOrderExtraValidator : AbstractValidator<UpdateProductionOrderExtraCommand>
{
    public UpdateProductionOrderExtraValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم البند مطلوب.").MaximumLength(150);
    }
}

internal sealed class UpdateProductionOrderExtraHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : ICommandHandler<UpdateProductionOrderExtraCommand>
{
    public async Task<Result> HandleAsync(UpdateProductionOrderExtraCommand command, CancellationToken ct = default)
    {
        if (command.Amount < 0)
        {
            return Result.Failure(CostingErrors.PriceInvalid);
        }

        ProductionOrderExtra? extra = await db.ProductionOrderExtras.FirstOrDefaultAsync(e => e.Id == command.Id, ct);
        if (extra is null)
        {
            return Result.Failure(CostingErrors.ExtraNotFound);
        }

        Result<ProductionOrder> order = await OrderExtrasRules.EditableOrderAsync(db, kitchenContext, timeProvider, extra.OrderId, ct);
        if (order.IsFailure)
        {
            return Result.Failure(order.Error);
        }

        extra.Update(command.NameAr.Trim(), command.Amount);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class OrderExtrasRules
{
    public const int DaysAfterProduce = 7;

    public static async Task<Result<ProductionOrder>> EditableOrderAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider, Guid orderId, CancellationToken ct)
    {
        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
        {
            return Result.Failure<ProductionOrder>(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionOrder>(scope.Error);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        bool editable = order.IsOpen
            || order.Status == ProductionOrderStatus.Produced && order.ProductionDate is { } produced && produced.AddDays(DaysAfterProduce) >= today;
        return editable ? Result.Success(order) : Result.Failure<ProductionOrder>(CostingErrors.ExtrasLocked);
    }
}

/// <summary>MC-A1 (M4): prefills a new order's extras from its meal's active extras - per-meal × the servings its whole
/// batches make, per-batch × batches. Stages rows; the caller saves with the order.</summary>
internal static class OrderExtrasFactory
{
    public static async Task PrefillAsync(KitchenDbContext db, IReadOnlyList<ProductionOrder> orders, CancellationToken ct)
    {
        Guid[] mealIds = [.. orders.Select(o => o.MealId).Distinct()];
        Dictionary<Guid, int> yields = await db.Meals.AsNoTracking().Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.YieldServings, ct);
        ILookup<Guid, MealCostExtra> extras = (await db.MealCostExtras.AsNoTracking().Where(e => mealIds.Contains(e.MealId) && e.IsActive).ToListAsync(ct))
            .ToLookup(e => e.MealId);
        foreach (ProductionOrder order in orders)
        {
            int yield = yields.GetValueOrDefault(order.MealId, 1);
            decimal batches = RecipeRequirement.Batches(order.Servings, yield);
            foreach (MealCostExtra extra in extras[order.MealId])
            {
                decimal amount = extra.Basis == CostExtraBasis.PerMeal ? extra.Amount * batches * yield : extra.Amount * batches;
                db.ProductionOrderExtras.Add(ProductionOrderExtra.Create(order.Id, extra.NameAr, amount));
            }
        }
    }
}

/// <summary>MC-A1 (M3): the snapshot entry points the price, recipe and extras handlers call after their own save.</summary>
internal static class CostingSnapshots
{
    public static async Task ForMealsAsync(
        KitchenDbContext db, IUnitCostEstimator estimator, IProductDirectory products, TimeProvider timeProvider, IReadOnlyCollection<Guid> mealIds, CancellationToken ct)
    {
        await MealStandardCostWriter.SnapshotAsync(
            db, new MealCostCalculator(db, estimator, products), mealIds, OrganizationCalendar.Today(timeProvider), timeProvider.GetUtcNow().UtcDateTime, ct);
        await db.SaveChangesAsync(ct);
    }

    public static async Task ForProductsAsync(
        KitchenDbContext db, IUnitCostEstimator estimator, IProductDirectory products, TimeProvider timeProvider, IReadOnlyCollection<Guid> productIds, CancellationToken ct) =>
        await ForMealsAsync(db, estimator, products, timeProvider, await MealStandardCostWriter.MealsUsingAsync(db, productIds, ct), ct);
}
