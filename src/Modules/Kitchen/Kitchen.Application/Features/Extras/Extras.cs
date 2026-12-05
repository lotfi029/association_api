using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

/// <summary>
/// KV2-K6 (BRD §10.4, FR-017 re-pointed to production lines): the extra's value and its rules, one place. Plan A1 (2026-12-05):
/// no approval - an extra is an <c>IsExtra</c> ingredient row of the line at once (EX-4) and the
/// line's own supply plan / material request covers it - there is no separate extra request or extra PO any more.
/// </summary>
internal static class ExtraRules
{
    public const string ExtraRefType = "KitchenLineExtra";

    /// <summary>PWK D6: an extra on an open line is covered like the line's approval - the store's free extra first,
    /// then the line's own warehouse, at once (<see cref="Production.LineWarehouseTake"/>).</summary>
    public static async Task<Result> TakeFromLineWarehouseAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, Guid extraId, DateTime now,
        CancellationToken ct)
    {
        if (await stock.GetStoreAsync(ct) is not { } store)
        {
            return Result.Success();
        }

        return await Production.LineWarehouseTake.TakeMissingAsync(db, stock, purchaseOrders, line, store.WarehouseId, ExtraRefType, extraId, now, ct);
    }

    public sealed record Valuation(decimal? UnitValue, decimal? Value);

    /// <summary>EX-2: the extra's value at the kitchen store's V3 rate (null when the store has none).</summary>
    public static async Task<Valuation> ValueAsync(IKitchenStockPosting stock, Guid itemId, decimal quantity, CancellationToken ct)
    {
        KitchenStoreInfo? store = await stock.GetStoreAsync(ct);
        IReadOnlyDictionary<Guid, decimal> rates = store is null ? new Dictionary<Guid, decimal>() : await stock.GetRatesAsync(store.WarehouseId, [itemId], ct);
        decimal? rate = rates.TryGetValue(itemId, out decimal r) && r > 0 ? r : null;
        return new Valuation(rate, rate is { } u ? decimal.Round(u * quantity, 2) : null);
    }

    /// <summary>Plan A1 (Q3): an extra is changed or removed only while its line has not produced it.</summary>
    public static bool Produced(ProductionLine line) => line.RunCount > 0 || !line.IsOpen;

    /// <summary>Plan A1: the optional fields' defaults - the kind from the line's own recipe rows, the reason Other, the charge
    /// Production. A value that is given must be valid (the validator checks).</summary>
    public static async Task<(ExtraKind Kind, ExtraReason Reason, ExtraCharge Charge)> DefaultsAsync(
        KitchenDbContext db, Guid lineId, Guid itemId, string? kind, string? reason, string? charge, CancellationToken ct)
    {
        if (!EnumInput.TryParseDefined(kind, out ExtraKind k))
        {
            bool inRecipe = await db.ProductionLineIngredients.AsNoTracking().AnyAsync(i => i.LineId == lineId && i.ItemId == itemId && !i.IsExtra, ct);
            k = inRecipe ? ExtraKind.RecipeIncrease : ExtraKind.OutsideRecipe;
        }

        ExtraReason r = EnumInput.TryParseDefined(reason, out ExtraReason pr) ? pr : ExtraReason.Other;
        ExtraCharge c = EnumInput.TryParseDefined(charge, out ExtraCharge pc) ? pc : ExtraCharge.Production;
        return (k, r, c);
    }

    /// <summary>Plan A1: after an extra is lowered or removed, what the line still holds of the item beyond what it now needs
    /// goes back to the kitchen store's shared stock (a <c>Released</c> movement at the store rate). The caller has saved the
    /// ingredient change first.</summary>
    public static async Task ReleaseSurplusAsync(
        KitchenDbContext db, IKitchenStockPosting stock, ProductionLine line, Guid itemId, Guid extraId, DateTime now, CancellationToken ct)
    {
        decimal required = (await LineMaterials.IngredientsAsync(db, [line.Id], ct)).Where(i => i.ItemId == itemId).Sum(i => i.PlannedTotal);
        LineItemBalance? balance = (await LineMaterials.BalancesAsync(db, [line.Id], ct)).FirstOrDefault(b => b.ItemId == itemId);
        if (balance is null)
        {
            return;
        }

        decimal surplus = Math.Round(balance.Retained - Math.Max(0, required - balance.Consumed), 3);
        if (surplus <= 0)
        {
            return;
        }

        decimal rate = 0;
        if (await stock.GetStoreAsync(ct) is { } store)
        {
            rate = (await stock.GetRatesAsync(store.WarehouseId, [itemId], ct)).GetValueOrDefault(itemId);
        }

        LineStock.Add(db, line, itemId, LineMaterialKind.Released, surplus, decimal.Round(surplus * rate, 2), null, null, ExtraRefType, extraId, now);
    }

    /// <summary>EX-4: an extra becomes an extra ingredient row of its line.</summary>
    public static Result Apply(KitchenDbContext db, ProductionExtra extra, ProductionLine line)
    {
        Result<ProductionLineIngredient> row = ProductionLineIngredient.Create(
            // KV2-RV (23): the extra is spread over the servings still to produce, not over servings already cooked.
            line.Id, extra.ProductId, extra.Quantity, line.OpenServings > 0 ? line.OpenServings : line.PlannedServings, true, extra.Id, extra.ChargeToOverhead);
        if (row.IsFailure)
        {
            return row.Error;
        }

        db.ProductionLineIngredients.Add(row.Value!);
        extra.AttachLine(row.Value!.Id);
        return Result.Success();
    }

    public static Guid? Employee(ICurrentUser user) => Guid.TryParse(user.UserId, out Guid id) ? id : null;
}

internal sealed class PreviewProductionExtraValidator : AbstractValidator<PreviewProductionExtraQuery>
{
    public PreviewProductionExtraValidator() => RuleFor(q => q.Quantity).GreaterThan(0).LessThanOrEqualTo(1_000_000_000m).WithMessage("الكمية يجب أن تكون أكبر من صفر.");
}

/// <summary>EX-2: the value and its effect on the line's estimated cost per serving.</summary>
internal sealed class PreviewProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<PreviewProductionExtraQuery, ProductionExtraPreview>
{
    public async Task<Result<ProductionExtraPreview>> HandleAsync(PreviewProductionExtraQuery query, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(l => l.Id == query.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        ExtraRules.Valuation v = await ExtraRules.ValueAsync(stock, query.ItemId, query.Quantity, ct);
        decimal? newPer = line.EstCost is { } est && v.Value is { } val ? decimal.Round((est + val) / line.PlannedServings, 4) : null;
        return CostVisibility.Redact(new ProductionExtraPreview(
            line.Id, query.ItemId, query.Quantity, v.UnitValue, v.Value, line.EstCost, line.EstPerServing, newPer),
            CostVisibility.ExtraMoneyVisible(currentUser));
    }
}

internal sealed class GetProductionExtrasValidator : AbstractValidator<GetProductionExtrasQuery>
{
    public GetProductionExtrasValidator() =>
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out ExtraStatus _)).WithMessage("حالة الطلب غير صالحة.");
}

internal sealed class GetProductionExtrasHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser, TimeProvider time)
    : IQueryHandler<GetProductionExtrasQuery, IReadOnlyList<ProductionExtraSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionExtraSummary>>> HandleAsync(GetProductionExtrasQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionExtra> rows = db.ProductionExtras.ApplyKitchenScope(kitchenContext);
        if (query.LineId is { } l)
        {
            rows = rows.Where(x => x.ProductionLineId == l);
        }

        if (EnumInput.TryParseDefined(query.Status, out ExtraStatus status))
        {
            rows = rows.Where(x => x.Status == status);
        }

        return Result.Success(await ExtraReads.SummariesAsync(db, kitchenContext, stock, currentUser, time, rows.OrderByDescending(x => x.RequestedAtUtc).Take(500), ct));
    }
}

internal sealed class GetProductionExtraHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser, TimeProvider time)
    : IQueryHandler<GetProductionExtraQuery, ProductionExtraSummary>
{
    public async Task<Result<ProductionExtraSummary>> HandleAsync(GetProductionExtraQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<ProductionExtraSummary> rows = await ExtraReads.SummariesAsync(
            db, kitchenContext, stock, currentUser, time, db.ProductionExtras.ApplyKitchenScope(kitchenContext).Where(x => x.Id == query.Id), ct);
        return rows.Count == 0 ? ExtraErrors.NotFound : rows[0];
    }
}

internal static class ExtraReads
{
    /// <summary>The rows with line, meal and item names and EX-6's «اقتراح تحديث الوصفة» (3+ extras of the same meal and
    /// item in 30 days).</summary>
    public static async Task<IReadOnlyList<ProductionExtraSummary>> SummariesAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser, TimeProvider time,
        IQueryable<ProductionExtra> query, CancellationToken ct)
    {
        List<ProductionExtra> rows = await query.AsNoTracking().ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        List<Guid> lineIds = [.. rows.Select(x => x.ProductionLineId).Distinct()];
        List<Guid> mealIds = [.. rows.Select(x => x.MealId).Distinct()];
        List<ProductionLine> lineRows = await db.ProductionLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToListAsync(ct);
        var lines = lineRows.ToDictionary(l => l.Id, l => l.Number);
        // Plan A1 (Q3): editable / removable only while the line has not produced the extra (ExtraRules.Produced).
        HashSet<Guid> openLines = [.. lineRows.Where(l => !ExtraRules.Produced(l)).Select(l => l.Id)];
        Dictionary<Guid, string> meals = await db.Meals.AsNoTracking().Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        var items = (await stock.GetItemsAsync([.. rows.Select(x => x.ProductId).Distinct()], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        DateTime since = time.GetUtcNow().UtcDateTime.AddDays(-30);
        HashSet<(Guid, Guid)> repeats = [.. (await db.ProductionExtras.ApplyKitchenScope(kitchenContext).AsNoTracking()
                .Where(x => x.Status == ExtraStatus.Approved && x.RequestedAtUtc >= since && mealIds.Contains(x.MealId))
                .GroupBy(x => new { x.MealId, x.ProductId }).Where(g => g.Count() >= 3).Select(g => g.Key).ToListAsync(ct))
            .Select(k => (k.MealId, k.ProductId))];
        bool money = CostVisibility.ExtraMoneyVisible(currentUser);
        return [.. rows.Select(x =>
        {
            bool editable = x.Status == ExtraStatus.Approved && openLines.Contains(x.ProductionLineId);
            return new ProductionExtraSummary(
                x.Id, x.Number, x.ProductionLineId, lines.GetValueOrDefault(x.ProductionLineId), x.MealId, meals.GetValueOrDefault(x.MealId), x.ProductId,
                items.GetValueOrDefault(x.ProductId), x.Kind.ToString(), x.Quantity, x.ReasonCategory.ToString(), x.ReasonText, x.Charge.ToString(),
                money ? x.EstimatedValue : null, x.Status.ToString(), x.RequestedByEmployeeId, x.RequestedAtUtc, repeats.Contains((x.MealId, x.ProductId)),
                editable, editable);
        })];
    }
}

/// <summary>The one writer of the extras status history (domain event, in the same transaction).</summary>
internal sealed class ProductionExtraStatusHistoryHandler(KitchenDbContext db, ICurrentUser currentUser, TimeProvider time)
    : IDomainEventHandler<ProductionExtraStatusChanged>
{
    public Task Handle(ProductionExtraStatusChanged domainEvent, CancellationToken ct)
    {
        Guid? employee = domainEvent.BySystem ? null : ExtraRules.Employee(currentUser);
        db.ProductionExtraStatusHistory.Add(ProductionExtraStatusHistory.Record(
            domainEvent.ExtraId, domainEvent.FromStatus, domainEvent.ToStatus, time.GetUtcNow().UtcDateTime, employee, domainEvent.Note));
        return Task.CompletedTask;
    }
}
