using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KD-5 (owner, 2026-12-01): the cost sheet of a production request - per item the quantity its lines consumed, priced by one rule
/// (the request's own price → the rate of the purchase receipts that brought the item for this request → the V3 value it left the
/// store at), and per meal the cost per serving. Live while the request is open; frozen (<see cref="ProductionRequestCostSheet"/>)
/// once every line is Produced, ClosedShort or Cancelled. Costing only - it never changes a V3 rate, a stock value or a run's cost.
/// </summary>
internal static class RequestCostSheets
{
    public const string Invoice = "Invoice";
    private const string PurchaseOrderSource = "PurchaseOrder";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

#pragma warning disable AMS0002 // the request's own lines and movements; every caller loaded the request (or one of its lines) through its kitchen gate
    public static async Task<RequestCostSheet> BuildAsync(KitchenDbContext db, IKitchenStockPosting stock, ProductionRequest request, CancellationToken ct)
    {
        var lines = await db.ProductionLines.AsNoTracking().Where(l => l.RequestId == request.Id)
            .Select(l => new { l.Id, l.MealId, l.Status, l.ProducedServings }).ToListAsync(ct);
        List<Guid> lineIds = [.. lines.Select(l => l.Id)];
        var movements = await db.LineMaterialMovements.AsNoTracking()
            .Where(m => lineIds.Contains(m.LineId) && (m.Kind == LineMaterialKind.Consumed
                || (m.Kind == LineMaterialKind.Received || m.Kind == LineMaterialKind.ReceiptCancelled) && m.SourceType == PurchaseOrderSource))
            .Select(m => new { m.LineId, m.ItemId, m.Kind, m.Qty, m.Value }).ToListAsync(ct);
        var consumed = movements.Where(m => m.Kind == LineMaterialKind.Consumed)
            .GroupBy(m => (m.LineId, m.ItemId)).ToDictionary(g => g.Key, g => (Qty: g.Sum(m => m.Qty), Value: g.Sum(m => m.Value)));
        var invoices = movements.Where(m => m.Kind != LineMaterialKind.Consumed).GroupBy(m => m.ItemId)
            .Select(g => new
            {
                g.Key,
                Qty = g.Sum(m => m.Kind == LineMaterialKind.Received ? m.Qty : -m.Qty),
                Value = g.Sum(m => m.Kind == LineMaterialKind.Received ? m.Value : -m.Value),
            })
            .Where(x => x.Qty > 0 && x.Value > 0).ToDictionary(x => x.Key, x => x.Value / x.Qty);
        var overrides = await db.ProductionRequestPriceOverrides.AsNoTracking().Where(o => o.RequestId == request.Id)
            .ToDictionaryAsync(o => o.ItemId, o => new { o.Price, o.Note }, ct);

        List<Guid> itemIds = [.. consumed.Keys.Select(k => k.ItemId).Distinct()];
        var names = (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        Dictionary<Guid, (decimal? Price, string Source, string? Note)> prices = [];
        List<CostSheetItem> items = [];
        foreach (Guid itemId in itemIds)
        {
            decimal qty = consumed.Where(c => c.Key.ItemId == itemId).Sum(c => c.Value.Qty);
            decimal stockValue = consumed.Where(c => c.Key.ItemId == itemId).Sum(c => c.Value.Value);
            (decimal? price, string source, string? note) = overrides.TryGetValue(itemId, out var o) ? (o.Price, PriceSources.Override, o.Note)
                : invoices.TryGetValue(itemId, out decimal inv) ? (inv, Invoice, null)
                : qty > 0 && stockValue > 0 ? (stockValue / qty, PriceSources.Stock, (string?)null)
                : ((decimal?)null, PriceSources.None, (string?)null);
            prices[itemId] = (price, source, note);
            items.Add(new CostSheetItem(
                itemId, names.GetValueOrDefault(itemId), Math.Round(qty, 3), price is { } p ? Math.Round(p, 6) : null, source,
                price is { } v ? Math.Round(qty * v, 2) : null, Math.Round(stockValue, 2), note));
        }

        items = [.. items.OrderBy(i => i.ItemNameAr, StringComparer.Ordinal).ThenBy(i => i.ItemId)];
        List<Guid> mealIds = [.. lines.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, string> mealNames = await db.Meals.AsNoTracking().Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        List<CostSheetMeal> meals = [];
        foreach (var meal in lines.Where(l => l.Status != ProductionLineStatus.Cancelled || consumed.Keys.Any(k => k.LineId == l.Id)).GroupBy(l => l.MealId))
        {
            HashSet<Guid> own = [.. meal.Select(l => l.Id)];
            List<decimal> values = [.. consumed.Where(c => own.Contains(c.Key.LineId) && prices[c.Key.ItemId].Price is not null)
                .Select(c => c.Value.Qty * prices[c.Key.ItemId].Price!.Value)];
            decimal? cost = values.Count > 0 ? Math.Round(values.Sum(), 2) : null;
            int servings = meal.Sum(l => l.ProducedServings);
            meals.Add(new CostSheetMeal(meal.Key, mealNames.GetValueOrDefault(meal.Key), servings, cost,
                cost is { } c2 && servings > 0 ? Math.Round(c2 / servings, 4) : null));
        }

        meals = [.. meals.OrderBy(m => m.MealNameAr, StringComparer.Ordinal).ThenBy(m => m.MealId)];
        decimal? total = items.Any(i => i.Value is not null) ? items.Sum(i => i.Value ?? 0) : null;
        int totalServings = meals.Sum(m => m.Servings);
        return new RequestCostSheet(request.Id, request.Number, false, null, items, meals, total, totalServings,
            total is { } t && totalServings > 0 ? Math.Round(t / totalServings, 4) : null);
    }

    /// <summary>Freezes the sheet once every line of the request is closed (and at least one was not cancelled). The caller saved
    /// the line's final state and saves after.</summary>
    public static async Task TryFreezeAsync(KitchenDbContext db, IKitchenStockPosting stock, Guid requestId, DateTime nowUtc, CancellationToken ct)
    {
        if (await db.ProductionRequestCostSheets.AnyAsync(s => s.RequestId == requestId, ct)
            || db.ProductionRequestCostSheets.Local.Any(s => s.RequestId == requestId))
        {
            return;
        }

        List<ProductionLineStatus> statuses = await db.ProductionLines.AsNoTracking().Where(l => l.RequestId == requestId).Select(l => l.Status).ToListAsync(ct);
        bool closed = statuses.Count > 0
            && statuses.All(s => s is ProductionLineStatus.Produced or ProductionLineStatus.ClosedShort or ProductionLineStatus.Cancelled)
            && statuses.Any(s => s != ProductionLineStatus.Cancelled);
        if (!closed)
        {
            return;
        }

        ProductionRequest request = await db.ProductionRequests.AsNoTracking().FirstAsync(r => r.Id == requestId, ct);
        RequestCostSheet sheet = await BuildAsync(db, stock, request, ct);
        db.ProductionRequestCostSheets.Add(ProductionRequestCostSheet.Freeze(requestId, JsonSerializer.Serialize(sheet, Json), nowUtc));
    }

    /// <summary>A request takes no more prices once its sheet is frozen or it is Completed / PartiallyCompleted / Cancelled.</summary>
    public static async Task<bool> IsClosedAsync(KitchenDbContext db, Guid requestId, CancellationToken ct)
    {
        if (await db.ProductionRequestCostSheets.AnyAsync(s => s.RequestId == requestId, ct))
        {
            return true;
        }

        var lines = await db.ProductionLines.AsNoTracking().Where(l => l.RequestId == requestId).Select(l => new { l.Status, l.RunCount }).ToListAsync(ct);
        ProductionRequestStatus status = ProductionRules.Derive([.. lines.Select(l => (l.Status, l.RunCount))]);
        return status is ProductionRequestStatus.Completed or ProductionRequestStatus.PartiallyCompleted or ProductionRequestStatus.Cancelled;
    }
#pragma warning restore AMS0002

    public static RequestCostSheet Read(ProductionRequestCostSheet frozen) =>
        JsonSerializer.Deserialize<RequestCostSheet>(frozen.Json, Json)! with { IsFrozen = true, FrozenAtUtc = frozen.FrozenAtUtc };

    public static RequestCostSheet Redact(RequestCostSheet s, bool visible) => visible ? s : s with
    {
        Items = [.. s.Items.Select(i => i with { UnitPrice = null, Value = null, StockValue = null })],
        Meals = [.. s.Meals.Select(m => m with { Cost = null, CostPerServing = null })],
        TotalCost = null,
        CostPerServing = null,
    };
}

/// <summary>KD-5: <c>GET /api/kitchen/production-requests/{id}/cost-sheet</c> - frozen once closed, otherwise live; money only with
/// <c>Kitchen.Costing.View</c>.</summary>
internal sealed class GetRequestCostSheetHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetRequestCostSheetQuery, RequestCostSheet>
{
    public async Task<Result<RequestCostSheet>> HandleAsync(GetRequestCostSheetQuery query, CancellationToken ct = default)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(r => r.Id == query.RequestId, ct);
        if (request is null)
        {
            return ProductionRequestErrors.NotFound;
        }

        ProductionRequestCostSheet? frozen = await db.ProductionRequestCostSheets.AsNoTracking().FirstOrDefaultAsync(s => s.RequestId == request.Id, ct);
        RequestCostSheet sheet = frozen is not null ? RequestCostSheets.Read(frozen) : await RequestCostSheets.BuildAsync(db, stock, request, ct);
        return RequestCostSheets.Redact(sheet, currentUser.HasPermission(KitchenPermissions.Costing.View));
    }
}

internal sealed class SetRequestPriceValidator : AbstractValidator<SetRequestPriceCommand>
{
    public SetRequestPriceValidator()
    {
        RuleFor(c => c.ItemId).NotEmpty();
        RuleFor(c => c.Price).GreaterThan(0).LessThanOrEqualTo(10_000_000m).WithMessage("السعر يجب أن يكون أكبر من صفر ولا يتجاوز 10,000,000.");
        RuleFor(c => c.Note).MaximumLength(ProductionRequestPriceOverride.NoteMaxLength);
    }
}

/// <summary>KD-5: <c>PUT /api/kitchen/production-requests/{id}/prices/{itemId}</c> (Costing.Manage) - the request's own price for one of
/// its materials, while the request is open.</summary>
internal sealed class SetRequestPriceHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser, TimeProvider time)
    : ICommandHandler<SetRequestPriceCommand>
{
    public async Task<Result> HandleAsync(SetRequestPriceCommand command, CancellationToken ct = default)
    {
        Result<ProductionRequest> loaded = await RequestPriceRules.LoadAsync(db, kitchenContext, command.RequestId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProductionRequest request = loaded.Value!;
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (await RequestCostSheets.IsClosedAsync(db, request.Id, ct))
        {
            return ProductionRequestErrors.Closed;
        }

        Result<RequestPlan> plan = await RequestMaterialsPlanner.BuildAsync(db, stock, purchaseOrders, request, ct);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        if (plan.Value!.Items.All(i => i.ItemId != command.ItemId))
        {
            return ProductionRequestErrors.PriceItemNotOnRequest;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        Guid? by = Guid.TryParse(currentUser.UserId, out Guid e) ? e : null;
        ProductionRequestPriceOverride? existing = await db.ProductionRequestPriceOverrides
            .FirstOrDefaultAsync(o => o.RequestId == request.Id && o.ItemId == command.ItemId, ct);
        if (existing is not null)
        {
            Result set = existing.Set(command.Price, command.Note, by, now);
            if (set.IsFailure)
            {
                return set;
            }
        }
        else
        {
            Result<ProductionRequestPriceOverride> created = ProductionRequestPriceOverride.Create(
                request.Id, command.ItemId, command.Price, command.Note, by, now);
            if (created.IsFailure)
            {
                return created.Error;
            }

            db.ProductionRequestPriceOverrides.Add(created.Value!);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>KD-5: <c>DELETE /api/kitchen/production-requests/{id}/prices/{itemId}</c> (Costing.Manage) - back to the default price.
/// A recorded BR-007 configuration exception (the audit log keeps the row).</summary>
internal sealed class RemoveRequestPriceHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<RemoveRequestPriceCommand>
{
    public async Task<Result> HandleAsync(RemoveRequestPriceCommand command, CancellationToken ct = default)
    {
        Result<ProductionRequest> loaded = await RequestPriceRules.LoadAsync(db, kitchenContext, command.RequestId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        ProductionRequest request = loaded.Value!;
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        if (await RequestCostSheets.IsClosedAsync(db, request.Id, ct))
        {
            return ProductionRequestErrors.Closed;
        }

        ProductionRequestPriceOverride? existing = await db.ProductionRequestPriceOverrides
            .FirstOrDefaultAsync(o => o.RequestId == request.Id && o.ItemId == command.ItemId, ct);
        if (existing is null)
        {
            return ProductionRequestErrors.PriceNotFound;
        }

        db.ProductionRequestPriceOverrides.Remove(existing);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class RequestPriceRules
{
    /// <summary>The request through the caller's kitchen scope (404). Two writes of one price meet on the (request, item) unique index (409).</summary>
    public static async Task<Result<ProductionRequest>> LoadAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid requestId, CancellationToken ct)
    {
        ProductionRequest? request = await db.ProductionRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.Id == requestId, ct);
        return request is null ? ProductionRequestErrors.NotFound : request;
    }
}
