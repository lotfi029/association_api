using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class GetProductionOrdersValidator : AbstractValidator<GetProductionOrdersQuery>
{
    public GetProductionOrdersValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<ProductionOrderStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid production order status.");
}

internal sealed class GetProductionOrdersHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, Suppliers.Contracts.ISupplierDirectory suppliers, Inventory.Contracts.IPurchaseOrderDirectory purchaseOrders)
    : IQueryHandler<GetProductionOrdersQuery, IReadOnlyList<ProductionOrderSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionOrderSummary>>> HandleAsync(GetProductionOrdersQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionOrder> orders = db.ProductionOrders.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            orders = orders.Where(o => o.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out ProductionOrderStatus status))
        {
            orders = orders.Where(o => o.Status == status);
        }

        // KW-A (K8), SE-A2 (F2): the latest active linked request per order, resolved in one query; the status
        // filter above accepts every status (AwaitingMaterials, Ready, MaterialsRejected, AwaitingPurchase).
        PagedList<ProductionOrderSummary> summaries = await orders
            .OrderByDescending(o => o.Number).ThenBy(o => o.Id)
            .Select(o => new ProductionOrderSummary(
                o.Id, o.Number, o.KitchenId, o.MealId, o.Servings, o.ProductionDate, o.Status.ToString(),
                null, null, o.SponsorSupplierId, null, o.PurchaseOrderId, null))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)
        var latest = (await OrderRequestLinks.ForOrdersAsync(db, kitchenContext, [.. summaries.Select(s => s.Id)], ct))
            .Where(x => x.Link.IsActive)
            .GroupBy(x => x.OrderId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedAtUtc).First().Link);

        // KS-A2 (P2/P14): sponsor names and purchase-order numbers, resolved server-side.
        Dictionary<Guid, string> sponsorNames = await Meals.Sponsors.NamesAsync(suppliers, summaries.Select(s => s.SponsorSupplierId), ct);
        Guid[] poIds = [.. summaries.Where(s => s.PurchaseOrderId is not null).Select(s => s.PurchaseOrderId!.Value).Distinct()];
        Dictionary<Guid, string> poNumbers = poIds.Length == 0 ? [] : (await purchaseOrders.GetAsync(poIds, ct)).ToDictionary(p => p.Id, p => p.Number);

        return Result.Success<IReadOnlyList<ProductionOrderSummary>>(new PagedList<ProductionOrderSummary>([.. summaries.Select(s => s with
        {
            SponsorNameAr = Meals.Sponsors.Name(sponsorNames, s.SponsorSupplierId),
            PurchaseOrderNumber = s.PurchaseOrderId is { } po ? poNumbers.GetValueOrDefault(po) : null,
            MaterialRequestId = latest.TryGetValue(s.Id, out LinkedRequestItem? link) ? link.Id : null,
            MaterialRequestNumber = latest.TryGetValue(s.Id, out LinkedRequestItem? linked) ? linked.Number : null,
        })], summaries.TotalCount));
    }
}

internal sealed class GetProductionOrderHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, Suppliers.Contracts.ISupplierDirectory suppliers, Inventory.Contracts.IPurchaseOrderDirectory purchaseOrders,
    ICurrentUser currentUser)
    : IQueryHandler<GetProductionOrderQuery, ProductionOrderDetail>
{
    public async Task<Result<ProductionOrderDetail>> HandleAsync(GetProductionOrderQuery query, CancellationToken ct = default)
    {
        ProductionOrder? order = await db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == query.Id, ct);
        if (order is null)
        {
            return Result.Failure<ProductionOrderDetail>(ProductionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, order.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionOrderDetail>(scope.Error);
        }

        List<ProductionOrderLineDetail> lines = await db.ProductionOrderLines
            .Where(l => l.OrderId == order.Id)
            .Select(l => new ProductionOrderLineDetail(l.Id, l.ProductId, l.PlannedQty, l.ActualQty, l.IsExtra, l.ExtraId, l.ChargeToOverhead))
            .ToListAsync(ct);

        // KFIX-1/F2: at most one row - MealBatches.ProductionOrderId is unique (K1).
        Guid? mealBatchId = await db.MealBatches
            .Where(b => b.ProductionOrderId == order.Id)
            .Select(b => (Guid?)b.Id)
            .FirstOrDefaultAsync(ct);

        List<(Guid OrderId, DateTime CreatedAtUtc, LinkedRequestItem Link)> linked = await OrderRequestLinks.ForOrdersAsync(db, kitchenContext, [order.Id], ct);
        LinkedRequestItem? latest = linked.Where(x => x.Link.IsActive).OrderByDescending(x => x.CreatedAtUtc).Select(x => x.Link).FirstOrDefault();

        return Result.Success(new ProductionOrderDetail(
            order.Id, order.Number, order.KitchenId, order.MealId, order.PlanLineId, order.Servings, order.ProductionDate,
            order.Status.ToString(), currentUser.HasPermission(KitchenPermissions.Costing.View) ? order.TotalCost : null, order.ValuedQty, order.UnvaluedQty, lines, mealBatchId, // FIX-2 (D2)
            latest?.Id, latest?.Number,
            order.SponsorSupplierId, Meals.Sponsors.Name(await Meals.Sponsors.NamesAsync(suppliers, [order.SponsorSupplierId], ct), order.SponsorSupplierId),
            order.PurchaseOrderId,
            order.PurchaseOrderId is { } poId ? (await purchaseOrders.GetAsync([poId], ct)).Select(p => p.Number).FirstOrDefault() : null,
            [.. linked.OrderBy(x => x.CreatedAtUtc).Select(x => x.Link)]));
    }
}

/// <summary>SE-A2 (F2): an order's linked requests (active and superseded), oldest first by link time.</summary>
internal static class OrderRequestLinks
{
    public static async Task<List<(Guid OrderId, DateTime CreatedAtUtc, LinkedRequestItem Link)>> ForOrdersAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IReadOnlyCollection<Guid> orderIds, CancellationToken ct)
    {
        var rows = await db.ProductionOrderRequests
            .Where(l => orderIds.Contains(l.ProductionOrderId))
            .Join(db.MaterialRequests.ApplyKitchenScope(kitchenContext), l => l.MaterialRequestId, r => r.Id,
                (l, r) => new { l.ProductionOrderId, l.CreatedAtUtc, l.IsActive, r.Id, r.Number, r.Purpose, r.Status })
            .ToListAsync(ct);
        return [.. rows.Select(r => (r.ProductionOrderId, r.CreatedAtUtc,
            new LinkedRequestItem(r.Id, r.Number, r.Purpose.ToString(), r.Status.ToString(), r.IsActive)))];
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetProductionOrdersPagingValidator : AbstractValidator<GetProductionOrdersQuery>
{
    public GetProductionOrdersPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
