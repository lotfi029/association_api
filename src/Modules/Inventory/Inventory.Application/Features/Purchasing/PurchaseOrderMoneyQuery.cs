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
/// scope and kitchen rules, 404 otherwise); the documents come from Finance's <see cref="IPurchaseOrderMoneyReader"/>, the
/// fund from its <see cref="IFundCheckReader"/> (no figure of a fund outside the caller's own).</summary>
internal sealed class GetPurchaseOrderMoneyHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, ICurrentUser currentUser,
    IKitchenWarehouseReader kitchenWarehouses, IPurchaseOrderMoneyReader money, IFundCheckReader funds,
    Beneficiaries.Contracts.Needs.INeedDirectory needs, IPurchaseOrderDirectory directory, IFundDirectory fundDirectory, TimeProvider timeProvider)
    : IQueryHandler<GetPurchaseOrderMoneyQuery, PurchaseOrderMoney>
{
    public async Task<Result<PurchaseOrderMoney>> HandleAsync(GetPurchaseOrderMoneyQuery query, CancellationToken ct = default)
    {
        Result<PurchaseOrderDetail> detail = await new GetPurchaseOrderHandler(db, warehouseContext, suppliers, currentUser, kitchenWarehouses, needs, directory, fundDirectory, timeProvider)
            .HandleAsync(new GetPurchaseOrderQuery(query.Id), ct);
        if (detail.IsFailure)
        {
            return Result.Failure<PurchaseOrderMoney>(detail.Error);
        }

        PurchaseOrderDetail order = detail.Value!;
        var estimate = PurchaseOrderEstimate.Of(order);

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

        FundCheck? fund = order.FundId is Guid fundId
            ? (await funds.CheckAsync([new FundCheckRequest(fundId, estimate.Remaining ?? 0)], ct)).FirstOrDefault()
            : null;
        bool exceeds = estimate.Remaining is > 0 && fund is { Enough: false };
        IReadOnlyList<PurchaseOrderMoneyDocument> documents = await money.GetDocumentsAsync(order.Id, ct);

        return Result.Success(new PurchaseOrderMoney(
            order.Id, estimate.Total, estimate.Remaining, estimate.UnpricedLines,
            PurchaseOrderEstimate.Round(Math.Abs(received)), PurchaseOrderEstimate.Round(Math.Abs(returned)),
            fund?.FundId ?? order.FundId, fund?.FundNameAr, fund?.Balance, fund?.Waiting, exceeds,
            [.. documents.Select(d => new PurchaseOrderMoneyDocumentItem(d.Id, d.Number, d.Type, d.Status, d.Amount, d.NeedsReview, d.Reversed, d.SourceReceiptId, d.Date))]));
    }
}
