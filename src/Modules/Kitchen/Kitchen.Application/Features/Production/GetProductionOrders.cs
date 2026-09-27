using BuildingBlocks;
using BuildingBlocks.Messaging;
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

        // KW-A (K8): the request number is resolved per row; the status filter above already
        // accepts the new statuses (AwaitingMaterials, Ready, MaterialsRejected).
        IQueryable<Domain.Requests.MaterialRequest> requests = db.MaterialRequests.ApplyKitchenScope(kitchenContext);
        List<ProductionOrderSummary> summaries = await orders
            .OrderByDescending(o => o.Number).ThenBy(o => o.Id)
            .Select(o => new ProductionOrderSummary(
                o.Id, o.Number, o.KitchenId, o.MealId, o.Servings, o.ProductionDate, o.Status.ToString(),
                o.MaterialRequestId,
                requests.Where(r => r.Id == o.MaterialRequestId).Select(r => r.Number).FirstOrDefault(),
                o.SponsorSupplierId, null, o.PurchaseOrderId, null))
            .ToListAsync(ct);

        // KS-A2 (P2/P14): sponsor names and purchase-order numbers, resolved server-side.
        Dictionary<Guid, string> sponsorNames = await Meals.Sponsors.NamesAsync(suppliers, summaries.Select(s => s.SponsorSupplierId), ct);
        Guid[] poIds = [.. summaries.Where(s => s.PurchaseOrderId is not null).Select(s => s.PurchaseOrderId!.Value).Distinct()];
        Dictionary<Guid, string> poNumbers = poIds.Length == 0 ? [] : (await purchaseOrders.GetAsync(poIds, ct)).ToDictionary(p => p.Id, p => p.Number);

        return Result.Success<IReadOnlyList<ProductionOrderSummary>>([.. summaries.Select(s => s with
        {
            SponsorNameAr = Meals.Sponsors.Name(sponsorNames, s.SponsorSupplierId),
            PurchaseOrderNumber = s.PurchaseOrderId is { } po ? poNumbers.GetValueOrDefault(po) : null,
        })]);
    }
}

internal sealed class GetProductionOrderHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, Suppliers.Contracts.ISupplierDirectory suppliers, Inventory.Contracts.IPurchaseOrderDirectory purchaseOrders)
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
            .Select(l => new ProductionOrderLineDetail(l.Id, l.ProductId, l.PlannedQty, l.ActualQty))
            .ToListAsync(ct);

        // KFIX-1/F2: at most one row - MealBatches.ProductionOrderId is unique (K1).
        Guid? mealBatchId = await db.MealBatches
            .Where(b => b.ProductionOrderId == order.Id)
            .Select(b => (Guid?)b.Id)
            .FirstOrDefaultAsync(ct);

        string? requestNumber = order.MaterialRequestId is { } requestId
            ? await db.MaterialRequests.Where(r => r.Id == requestId).Select(r => r.Number).FirstOrDefaultAsync(ct)
            : null;

        return Result.Success(new ProductionOrderDetail(
            order.Id, order.Number, order.KitchenId, order.MealId, order.PlanLineId, order.Servings, order.ProductionDate,
            order.Status.ToString(), order.TotalCost, order.ValuedQty, order.UnvaluedQty, lines, mealBatchId,
            order.MaterialRequestId, requestNumber,
            order.SponsorSupplierId, Meals.Sponsors.Name(await Meals.Sponsors.NamesAsync(suppliers, [order.SponsorSupplierId], ct), order.SponsorSupplierId),
            order.PurchaseOrderId,
            order.PurchaseOrderId is { } poId ? (await purchaseOrders.GetAsync([poId], ct)).Select(p => p.Number).FirstOrDefault() : null));
    }
}
