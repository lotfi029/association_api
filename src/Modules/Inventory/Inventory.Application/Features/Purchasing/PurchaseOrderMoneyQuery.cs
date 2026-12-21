using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using Inventory.Contracts;
using Inventory.Contracts.Purchasing;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Purchasing;

/// <summary>PO-6S (G2/G3): the order's money section. The order is read through <see cref="GetPurchaseOrderHandler"/> (its
/// scope and kitchen rules, 404 otherwise); the documents and the fund come from Finance's <see cref="IPurchaseOrderMoneyReader"/>.</summary>
internal sealed class GetPurchaseOrderMoneyHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, ICurrentUser currentUser,
    IKitchenWarehouseReader kitchenWarehouses, IPurchaseOrderMoneyReader money, Beneficiaries.Contracts.Needs.INeedDirectory needs)
    : IQueryHandler<GetPurchaseOrderMoneyQuery, PurchaseOrderMoney>
{
    public async Task<Result<PurchaseOrderMoney>> HandleAsync(GetPurchaseOrderMoneyQuery query, CancellationToken ct = default)
    {
        Result<PurchaseOrderDetail> detail = await new GetPurchaseOrderHandler(db, warehouseContext, suppliers, currentUser, kitchenWarehouses, needs)
            .HandleAsync(new GetPurchaseOrderQuery(query.Id), ct);
        if (detail.IsFailure)
        {
            return Result.Failure<PurchaseOrderMoney>(detail.Error);
        }

        PurchaseOrderDetail order = detail.Value!;
        int unpriced = order.Lines.Count(l => l.EstimatedUnitCost is null);
        decimal? estimated = unpriced == order.Lines.Count && order.Lines.Count > 0 ? null
            : Round(order.Lines.Where(l => l.EstimatedUnitCost is not null).Sum(l => l.Quantity * l.EstimatedUnitCost!.Value));
        bool open = order.Status is nameof(PurchaseOrderStatus.Draft) or nameof(PurchaseOrderStatus.InProgress) or nameof(PurchaseOrderStatus.PartiallyReceived);
        decimal? remaining = !open ? 0 : estimated is null ? null
            : Round(order.Lines.Where(l => l.EstimatedUnitCost is not null)
                .Sum(l => Math.Max(0, l.Quantity - l.ReceivedQuantity) * l.EstimatedUnitCost!.Value));

#pragma warning disable AMS0002 // the order was read through GetPurchaseOrderHandler's warehouse scope; these are its own receipts and their returns
        List<Guid> receiptIds = await db.StockDocuments.AsNoTracking()
            .Where(d => d.PurchaseOrderId == order.Id && d.DocType == DocType.PurchaseReceipt && !d.IsReturn && d.IsActive && d.Status == DocStatus.Submitted)
            .Select(d => d.Id).ToListAsync(ct);
        decimal received = receiptIds.Count == 0 ? 0 : await db.StockDocumentItems.AsNoTracking()
            .Where(l => receiptIds.Contains(l.DocumentId)).SumAsync(l => (decimal?)l.Amount, ct) ?? 0;
        decimal returned = receiptIds.Count == 0 ? 0 : await db.StockDocumentItems.AsNoTracking()
            .Where(l => db.StockDocuments.Any(d => d.Id == l.DocumentId && d.IsReturn && d.ReturnAgainstId != null
                && receiptIds.Contains(d.ReturnAgainstId.Value) && d.IsActive && d.Status == DocStatus.Submitted))
            .SumAsync(l => (decimal?)l.Amount, ct) ?? 0;
#pragma warning restore AMS0002

        PurchaseOrderFundBalance? fund = order.FundId is Guid fundId ? await money.GetFundBalanceAsync(fundId, ct) : null;
        bool exceeds = fund is not null && remaining is > 0 && remaining > fund.Balance - fund.PendingExpenses;
        IReadOnlyList<PurchaseOrderMoneyDocument> documents = await money.GetDocumentsAsync(order.Id, ct);

        return Result.Success(new PurchaseOrderMoney(
            order.Id, estimated, remaining, unpriced, Round(Math.Abs(received)), Round(Math.Abs(returned)),
            fund?.FundId ?? order.FundId, fund?.FundNameAr, fund?.Balance, fund?.PendingExpenses, exceeds,
            [.. documents.Select(d => new PurchaseOrderMoneyDocumentItem(d.Id, d.Number, d.Type, d.Status, d.Amount, d.NeedsReview, d.Reversed, d.SourceReceiptId, d.Date))]));
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
