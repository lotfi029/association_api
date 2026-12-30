using Inventory.Application.Features.Purchasing;
using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Notifications.Contracts.Kinds;
using Notifications.Contracts.Waiting;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Waiting;

/// <summary>Kind 16: the receipts of the last weeks that brought something in for a purchase order, each told to the person who made the
/// order and to nobody else. An order that nobody made (the kitchen's automatic purchase) is told to nobody. A cancelled receipt is not in
/// the answer, and closing an order short is no receipt.</summary>
internal sealed class PurchaseOrderReceivedWaiting(
    InventoryDbContext db, IWarehouseContext warehouses, ISupplierDirectory suppliers, TimeProvider timeProvider) : IWaitingSource
{
    private const int InFull = 0;
    private const int InPart = 1;

    /// <summary>Long enough for a check to see every receipt, however long the server was down; after it the receipt is left out, so that
    /// its matter ends and is deleted in its time.</summary>
    private static readonly TimeSpan AnsweredFor = TimeSpan.FromDays(30);

    public IReadOnlyList<int> Kinds => [InventoryKinds.PurchaseOrderReceived];

    public bool StartsWithHistory => true;

    public async Task<IReadOnlyList<WaitingRecord>> GetAsync(CancellationToken ct = default)
    {
        DateTime since = (timeProvider.GetUtcNow() - AnsweredFor).UtcDateTime;
        IQueryable<StockDocument> receipts = db.StockDocuments.ApplyWarehouseScope(warehouses)
            .Where(d => d.DocType == DocType.PurchaseReceipt && !d.IsReturn && d.Status == DocStatus.Submitted);
        var received = await receipts.Where(d => d.SubmittedAtUtc >= since)
            .Join(db.PurchaseOrders.ApplyWarehouseScope(warehouses), d => d.PurchaseOrderId, o => o.Id, (d, o) => new { Receipt = d, Order = o })
            .Where(x => x.Order.CreatedByEmployeeId != null
                && (x.Order.Status == PurchaseOrderStatus.Received || x.Order.Status == PurchaseOrderStatus.PartiallyReceived || x.Order.Status == PurchaseOrderStatus.ClosedShort))
            .Select(x => new
            {
                x.Receipt.Id,
                OrderId = x.Order.Id,
                x.Order.Number,
                x.Order.SupplierId,
                x.Order.CreatedByEmployeeId,
                // The last receipt is the one that completed it: an earlier one brought a part.
                CompletedIt = x.Order.Status == PurchaseOrderStatus.Received
                    && !receipts.Any(later => later.PurchaseOrderId == x.Order.Id && later.SubmittedAtUtc > x.Receipt.SubmittedAtUtc),
            })
            .ToListAsync(ct);
        Dictionary<Guid, string> names = await PurchaseOrderReads.SupplierNamesAsync(suppliers, received.Select(r => r.SupplierId), ct);

        return
        [
            .. from r in received
               let supplier = r.SupplierId is { } id ? names.GetValueOrDefault(id) : null
               select new WaitingRecord(InventoryKinds.PurchaseOrderReceived, r.Id, supplier is null ? r.Number : $"{r.Number} · {supplier}", [])
               {
                   OpensId = r.OrderId,
                   Text = r.CompletedIt ? InFull : InPart,
                   OnlyEmployeeId = r.CreatedByEmployeeId,
               },
        ];
    }
}
