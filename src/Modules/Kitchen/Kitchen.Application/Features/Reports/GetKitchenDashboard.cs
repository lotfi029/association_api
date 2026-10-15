using BuildingBlocks;
using BuildingBlocks.Messaging;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

/// <summary>Kitchen.Dashboard.View. Every count kitchen-scoped, and optionally narrowed further
/// to one kitchen - this module has no org-wide-by-design exemption the way Inventory's own
/// dashboard needs one for its own needs-fulfilment count (nothing here lacks a kitchen).
/// <see cref="KitchenDashboard.ExpiredRawMaterialLots"/> is R7's own flag, counted directly rather
/// than requiring a second call to the stock report. <see cref="KitchenDashboard.ExpiredMealsNotWrittenOff"/>
/// is deliberately the SAME candidate query <c>MealExpiryWriteOffJob</c> itself runs - "how many
/// are waiting for the next tick," not a separate definition of "expired."</summary>
internal sealed class GetKitchenDashboardHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : IQueryHandler<GetKitchenDashboardQuery, KitchenDashboard>
{
    public async Task<Result<KitchenDashboard>> HandleAsync(GetKitchenDashboardQuery query, CancellationToken ct = default)
    {
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(timeProvider);

        IQueryable<Domain.Deliveries.KitchenDelivery> deliveries = db.KitchenDeliveries.ApplyKitchenScope(kitchenContext)
            .Where(d => d.Status == KitchenDeliveryStatus.Pending);

        IQueryable<Domain.Meals.MealBatch> batches = db.MealBatches.ApplyKitchenScope(kitchenContext);

        IQueryable<Domain.Requests.MaterialRequest> requests = db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .Where(r => r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyIssued);

        IQueryable<Domain.Stock.KitchenStock> stock = db.KitchenStock.ApplyKitchenScope(kitchenContext)
            .Where(s => s.Quantity > 0 && s.ExpiryDate != null && s.ExpiryDate < today);

        if (query.KitchenId is { } kitchenId)
        {
            deliveries = deliveries.Where(d => d.KitchenId == kitchenId);
            batches = batches.Where(b => b.KitchenId == kitchenId);
            requests = requests.Where(r => r.KitchenId == kitchenId);
            stock = stock.Where(s => s.KitchenId == kitchenId);
        }

        int pendingDeliveries = await deliveries.CountAsync(ct);

        int mealsExpiringSoon = await batches
            .CountAsync(b => b.RemainingQty > 0 && b.UseByUtc > nowUtc && b.UseByUtc <= nowUtc.AddHours(2), ct);

        int expiredMealsNotWrittenOff = await batches
            .CountAsync(b => b.RemainingQty > 0 && b.UseByUtc <= nowUtc, ct);

        int openRequests = await requests.CountAsync(ct);

        int expiredRawMaterialLots = await stock.CountAsync(ct);

        // KFIX-1/F9: quantities per product, alongside the existing lot count - the same
        // predicate, grouped instead of counted.
        List<ExpiredMaterialQty> expiredRawMaterials = await stock
            .GroupBy(s => s.ProductId)
            .Select(g => new ExpiredMaterialQty(g.Key, g.Sum(s => s.Quantity)))
            .ToListAsync(ct);

        // KW-A (K10): production orders waiting on materials, and ready to cook.
        IQueryable<Domain.Production.ProductionOrder> productionOrders = db.ProductionOrders.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } orderKitchenId)
        {
            productionOrders = productionOrders.Where(o => o.KitchenId == orderKitchenId);
        }

        int ordersReady = await productionOrders.CountAsync(o => o.Status == ProductionOrderStatus.Ready, ct);
        int ordersAwaitingMaterials = await productionOrders.CountAsync(o => o.Status == ProductionOrderStatus.AwaitingMaterials, ct);

        // KX: extras waiting for a decision, and approved extras whose purchase was cancelled (C5 - needs action).
        IQueryable<Domain.Production.ProductionExtra> extras = db.ProductionExtras.AsNoTracking().ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } extraKitchenId)
        {
            extras = extras.Where(e => e.KitchenId == extraKitchenId);
        }

        int extrasPending = await extras.CountAsync(e => e.Status == ExtraStatus.PendingApproval, ct);
        // KXF-5 (W1): the badge's needs-action definition (a reduce resolves it); `extras` is already kitchen-scoped.
        IQueryable<Domain.Production.ProductionExtra> purchaseCancelled = Kitchen.Infrastructure.Extras.ExtraNeedsAction.Apply(extras, kitchenContext);
        int extrasPurchaseCancelled = await purchaseCancelled.CountAsync(ct);
        var action = await purchaseCancelled.OrderBy(e => e.RequestedAtUtc).ThenBy(e => e.Id).Take(20)
            .Select(e => new { e.Id, e.Number, e.ProductionOrderId })
            .ToListAsync(ct);
        Dictionary<Guid, string> orderNumbers = await Extras.ProductionOrderNumbers.GetAsync(db, [.. action.Select(a => a.ProductionOrderId).Distinct()], ct);

        return Result.Success(new KitchenDashboard(
            pendingDeliveries, mealsExpiringSoon, expiredMealsNotWrittenOff, openRequests, expiredRawMaterialLots, expiredRawMaterials,
            ordersReady, ordersAwaitingMaterials, extrasPending, extrasPurchaseCancelled,
            [.. action.Select(a => new ExtraActionItem(a.Id, a.Number, a.ProductionOrderId, orderNumbers.GetValueOrDefault(a.ProductionOrderId, string.Empty),
                nameof(ExtraSourceStatus.PurchaseCancelled)))]));
    }
}
