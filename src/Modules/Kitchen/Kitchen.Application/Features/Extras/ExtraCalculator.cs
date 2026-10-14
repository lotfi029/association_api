using BuildingBlocks;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Meals;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Application.Features.Extras;

/// <summary>What one extra would take from where, what it is worth and whether it needs approval.</summary>
internal sealed record ExtraEstimate(
    ExtraKind Kind, decimal FromKitchen, decimal FromStore, decimal ToPurchase, decimal? UnitValue, decimal? Value,
    decimal? PlannedMaterialCost, bool ApprovalRequired, string ApprovalReason, KitchenExtraLimits Limits, IReadOnlyList<string> Warnings);

/// <summary>
/// KX (FR-017.4/.5/.7, X-D2/X-D3/X-D5): the ONE computation behind the preview, the create and the approval - so the
/// figures a user previewed are the ones the server decides on (recomputed at approval, stock may have moved).
/// <para><b>Split (X-D5), in order:</b> (a) the kitchen's free stock (<see cref="KitchenFreeStock"/>, FIX-1 A4's one rule,
/// this order's own reservation excluded) beyond what the order's own lines already need of the product - consumed at
/// Produce, no request; (b) the kitchen's store net of open requests (<see cref="IKitchenStoreStockReader"/>), or the main
/// inventory for a kitchen with no store (S5) - an Extra request; (c) the rest - a purchase. Nothing is reserved: an
/// extra competes for stock like any order line, and Produce stays all-or-nothing (FEFO).</para>
/// <para><b>Value:</b> <see cref="IIngredientValueSource"/> (the kitchen's valued lots, else the E4 estimate) × quantity.
/// <b>Approval (X-D2/X-D3):</b> needed when the value is unknown, above <c>Kitchen.ExtraApprovalLimit</c>, or above
/// <c>Kitchen.ExtraApprovalPercent</c> % of the order's planned material cost (its recipe lines' planned quantities at the
/// same unit values; an unpriced line counts 0 - so an order with no priced lines needs approval for any priced extra).</para>
/// </summary>
internal sealed class ExtraCalculator(
    KitchenDbContext db, IKitchenContext kitchenContext, BuildingBlocks.ICurrentUser currentUser, IKitchenStoreStockReader stores,
    IIngredientValueSource values, IKitchenExtraSettingsReader settings, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
{
    private static readonly string[] OpenPurchaseOrderStatuses = ["Draft", "Sent", "PartiallyReceived"];

    public async Task<ExtraEstimate> EstimateAsync(
        ProductionOrder order, ProductionPlan? plan, Guid productId, decimal quantity, Guid? excludeExtraId, CancellationToken ct)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly asOf = KitchenFreeStock.AsOfFor(today, plan?.PlanDate);

        bool inRecipe = await db.RecipeIngredients.AnyAsync(i => i.MealId == order.MealId && i.ProductId == productId && i.IsActive, ct);
        ExtraKind kind = inRecipe ? ExtraKind.RecipeIncrease : ExtraKind.OutsideRecipe;

        List<ProductionOrderLine> orderLines = await db.ProductionOrderLines.Where(l => l.OrderId == order.Id).ToListAsync(ct);
        decimal existingNeed = orderLines.Where(l => l.ProductId == productId).Sum(l => l.ActualQty);

        KitchenFreeStockSnapshot free = await KitchenFreeStock.ReadAsync(db, order.KitchenId, [order.Id], asOf, ct);
        decimal fromKitchen = Math.Min(quantity, Math.Max(0, free.Free(productId) - existingNeed));

        bool hasStore = (await stores.GetStoresAsync(order.KitchenId, ct)).Count > 0;
        KitchenStoreStockRef? store = (await stores.GetAsync(order.KitchenId, [productId], asOf, ct)).FirstOrDefault();
        decimal storeAvailable = store is null ? 0 : hasStore ? store.InKitchenStores : store.InMainInventory;
        decimal fromStore = Math.Min(quantity - fromKitchen, Math.Max(0, storeAvailable));
        decimal toPurchase = quantity - fromKitchen - fromStore;

        Guid[] priced = [.. orderLines.Where(l => !l.IsExtra).Select(l => l.ProductId).Append(productId).Distinct()];
        IReadOnlyDictionary<Guid, IngredientUnitValue> unitValues = await values.GetUnitValuesAsync(order.KitchenId, priced, asOf, ct);
        decimal? unitValue = unitValues.GetValueOrDefault(productId)?.UnitValue;
        decimal? value = unitValue is { } u ? Math.Round(u * quantity, 2) : null;
        decimal plannedCost = Math.Round(orderLines.Where(l => !l.IsExtra)
            .Sum(l => l.PlannedQty * (unitValues.GetValueOrDefault(l.ProductId)?.UnitValue ?? 0)), 2);

        KitchenExtraLimits limits = await settings.GetAsync(ct);
        (bool required, string reason) = value switch
        {
            null => (true, "UnknownValue"),
            { } v when v > limits.ApprovalLimit => (true, "OverLimit"),
            { } v when v > plannedCost * limits.ApprovalPercent / 100m => (true, "OverPercent"),
            _ => (false, "WithinLimit"),
        };

        List<string> warnings = [];
        bool duplicate = await db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser)
            .AnyAsync(e => e.ProductionOrderId == order.Id && e.ProductId == productId && e.Id != excludeExtraId
                && (e.Status == ExtraStatus.PendingApproval || e.Status == ExtraStatus.Approved), ct);
        if (duplicate)
        {
            warnings.Add("DuplicateExtra");
        }

        if (await HasOpenPurchaseOrderAsync(order, plan, productId, ct))
        {
            warnings.Add("OpenPurchaseOrder");
        }

        if (inRecipe)
        {
            warnings.Add("InRecipe");
        }

        if (value is null)
        {
            warnings.Add("UnknownValue");
        }

        return new ExtraEstimate(kind, fromKitchen, fromStore, toPurchase, unitValue, value, plannedCost, required, reason, limits, warnings);
    }

    /// <summary>FR-005.10 / X-D9: a warning only - an open purchase order of this kitchen's production already buys the
    /// product (the order's own PO, its plan's, or another live extra's).</summary>
    private async Task<bool> HasOpenPurchaseOrderAsync(ProductionOrder order, ProductionPlan? plan, Guid productId, CancellationToken ct)
    {
        List<Guid> ids = [.. await db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser)
            .Where(e => e.KitchenId == order.KitchenId && e.Status == ExtraStatus.Approved && e.PurchaseOrderId != null)
            .Select(e => e.PurchaseOrderId!.Value)
            .ToListAsync(ct)];
        if (order.PurchaseOrderId is { } own)
        {
            ids.Add(own);
        }

        if (plan?.PurchaseOrderId is { } planPo)
        {
            ids.Add(planPo);
        }

        if (ids.Count == 0)
        {
            return false;
        }

        Guid[] distinct = [.. ids.Distinct()];
        HashSet<Guid> open = [.. (await purchaseOrders.GetAsync(distinct, ct)).Where(p => OpenPurchaseOrderStatuses.Contains(p.Status)).Select(p => p.Id)];
        if (open.Count == 0)
        {
            return false;
        }

        IReadOnlyDictionary<Guid, IReadOnlyList<PurchaseOrderLineRef>> lines = await purchaseOrders.GetLinesManyAsync([.. open], ct);
        return lines.Values.Any(l => l.Any(x => x.ProductId == productId && x.ReceivedQuantity < x.Quantity));
    }

    /// <summary>The order's meal, for the preview and the reads.</summary>
    public async Task<Meal?> MealAsync(Guid mealId, CancellationToken ct) => await db.Meals.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mealId, ct);
}
