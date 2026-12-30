using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using Inventory.Contracts.Purchasing;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Kitchen.Contracts;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Purchasing;

/// <summary>What an order is worth by its lines' estimates: <see cref="Total"/> = Σ ordered × estimate, <see cref="Remaining"/> =
/// what is still to arrive × estimate (0 once the order is closed). Both null when no line has an estimate.</summary>
internal sealed record PurchaseOrderEstimate(decimal? Total, decimal? Remaining, int UnpricedLines)
{
    public static PurchaseOrderEstimate Of(PurchaseOrderDetail order)
    {
        List<PurchaseOrderLineDetail> priced = [.. order.Lines.Where(l => l.EstimatedUnitCost is not null)];
        int unpriced = order.Lines.Count - priced.Count;
        bool open = order.Status is nameof(PurchaseOrderStatus.Draft) or nameof(PurchaseOrderStatus.InProgress) or nameof(PurchaseOrderStatus.PartiallyReceived);
        decimal? total = priced.Count == 0 && order.Lines.Count > 0 ? null
            : Round(priced.Sum(l => l.Quantity * l.EstimatedUnitCost!.Value));
        decimal? remaining = !open ? 0 : total is null ? null
            : Round(priced.Sum(l => Math.Max(0, l.Quantity - l.ReceivedQuantity) * l.EstimatedUnitCost!.Value));
        return new PurchaseOrderEstimate(total, remaining, unpriced);
    }

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>association_docs#138: does the order's fund cover what remains to receive? For a store order and a kitchen order alike.
/// The order is read through <see cref="GetPurchaseOrderHandler"/> (its scope and kitchen rules, 404 otherwise); the amount is its
/// own estimate, never the request's. No source is passed to Finance: the order's waiting expenses are for what was received
/// already, which the remaining amount doesn't hold.</summary>
internal sealed class GetPurchaseOrderFundCheckHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, ICurrentUser currentUser,
    IKitchenWarehouseReader kitchenWarehouses, IFundCheckReader funds, Beneficiaries.Contracts.Needs.INeedDirectory needs,
    IPurchaseOrderDirectory directory, IFundDirectory fundDirectory, TimeProvider timeProvider)
    : IQueryHandler<GetPurchaseOrderFundCheckQuery, PurchaseOrderFundCheck?>
{
    public async Task<Result<PurchaseOrderFundCheck?>> HandleAsync(GetPurchaseOrderFundCheckQuery query, CancellationToken ct = default)
    {
        Result<PurchaseOrderDetail> detail = await new GetPurchaseOrderHandler(db, warehouseContext, suppliers, currentUser, kitchenWarehouses, needs, directory, fundDirectory, timeProvider)
            .HandleAsync(new GetPurchaseOrderQuery(query.Id), ct);
        if (detail.IsFailure)
        {
            return Result.Failure<PurchaseOrderFundCheck?>(detail.Error);
        }

        PurchaseOrderDetail order = detail.Value!;
        if (order.FundId is not Guid fundId || PurchaseOrderEstimate.Of(order).Remaining is not (> 0 and decimal amount))
        {
            return Result.Success<PurchaseOrderFundCheck?>(null);
        }

        FundCheck? fund = (await funds.CheckAsync([new FundCheckRequest(fundId, amount)], ct)).FirstOrDefault();
        return Result.Success(fund is null ? null : new PurchaseOrderFundCheck(
            fund.FundId, fund.FundNameAr, fund.IsActive, MaySeeAmount(order) ? amount : null, fund.Balance, fund.Waiting, fund.Missing, fund.Enough));
    }

    /// <summary>The order's total is shown with Finance.Transactions.View (as its money section), and on a kitchen order with
    /// Kitchen.Costing.View, the kitchen's own rule.</summary>
    private bool MaySeeAmount(PurchaseOrderDetail order) =>
        currentUser.HasPermission(FinancePermissions.Transactions.View)
        || (order.ToKitchen || order.KitchenRaised) && currentUser.HasPermission(KitchenPermissions.Costing.View);
}
