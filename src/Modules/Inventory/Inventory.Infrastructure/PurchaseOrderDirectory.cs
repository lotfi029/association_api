using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure;

/// <summary>KS-A2 (P14): <see cref="IPurchaseOrderDirectory"/> - number and status by id, for the kitchen's
/// order DTOs. <b>AMS0002-exempt, per-method</b>: the ids come from material requests / lines the Kitchen caller has
/// already read through its own kitchen scope; only number/status leave this method.</summary>
internal sealed class PurchaseOrderDirectory(InventoryDbContext db) : IPurchaseOrderDirectory
{
#pragma warning disable AMS0002 // ids from kitchen-scoped material requests; number/status only - see class doc comment
    public async Task<IReadOnlyList<PurchaseOrderRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Number, p.Status, p.WarehouseId, p.SupplierId, p.SentAtUtc, p.KitchenApprovedAtUtc, p.CreatedAtUtc, p.SentForApprovalAtUtc, Manual = p.Source == PurchaseOrderSource.Manual })
            .ToListAsync(ct);

        // FIX-4 (m10): a Received or ClosedShort PO was received when its latest confirmed linked receipt was confirmed
        // (the receipt ledger row's date) - not the PO's own UpdatedAtUtc, and not null for ClosedShort.
        Guid[] done = [.. orders
            .Where(p => p.Status is Domain.Enums.PurchaseOrderStatus.Received or Domain.Enums.PurchaseOrderStatus.ClosedShort)
            .Select(p => p.Id)];
        Dictionary<Guid, DateTime> receivedAt = done.Length == 0
            ? []
            : await db.StockDocuments.AsNoTracking()
                .Where(r => r.DocType == DocType.PurchaseReceipt && !r.IsReturn && r.PurchaseOrderId != null && done.Contains(r.PurchaseOrderId.Value)
                    && r.Status == DocStatus.Submitted && r.IsActive && r.SubmittedAtUtc != null)
                .GroupBy(r => r.PurchaseOrderId!.Value)
                .Select(g => new { g.Key, At = g.Max(r => r.SubmittedAtUtc!.Value) })
                .ToDictionaryAsync(x => x.Key, x => x.At, ct);

        return [.. orders.Select(p => new PurchaseOrderRef(
            p.Id, p.Number, p.Status.ToString(), p.WarehouseId, p.SupplierId, p.SentAtUtc,
            receivedAt.TryGetValue(p.Id, out DateTime at) ? at : null, p.KitchenApprovedAtUtc, p.CreatedAtUtc,
            p.SentForApprovalAtUtc, AwaitsFinance(p.Status, p.Manual, p.SentForApprovalAtUtc)))];
    }

    public async Task<IReadOnlyList<PurchaseOrderItemTotal>> GetItemTotalsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.PurchaseOrderLines.AsNoTracking()
            .Where(l => ids.Contains(l.PurchaseOrderId))
            .Select(l => new { l.PurchaseOrderId, l.ProductId, Ordered = l.Quantity * l.ConversionFactor, Received = l.ReceivedQuantity * l.ConversionFactor })
            .ToListAsync(ct);
        return [.. rows.GroupBy(r => (r.PurchaseOrderId, r.ProductId))
            .Select(g => new PurchaseOrderItemTotal(g.Key.PurchaseOrderId, g.Key.ProductId, g.Sum(r => r.Ordered), g.Sum(r => r.Received)))];
    }

    /// <summary>KH: the open POs of production - into the kitchen store or raised by a production line - one query. Org-wide
    /// by design: number, status and dates only.</summary>
    public async Task<IReadOnlyList<PurchaseOrderRef>> ListOpenForKitchenAsync(CancellationToken ct = default)
    {
        Guid[] storeIds = await db.Warehouses.AsNoTracking().Where(w => w.IsKitchenStore).Select(w => w.Id).ToArrayAsync(ct);
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Where(p => (storeIds.Contains(p.WarehouseId) || p.ExternalRefType != null && p.ExternalRefType.StartsWith("Kitchen"))
                && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.KitchenApproved
                    || p.Status == PurchaseOrderStatus.Sent || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .OrderBy(p => p.Number).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Number, p.Status, p.WarehouseId, p.SupplierId, p.SentAtUtc, p.KitchenApprovedAtUtc, p.CreatedAtUtc, p.SentForApprovalAtUtc, Manual = p.Source == PurchaseOrderSource.Manual })
            .ToListAsync(ct);
        return [.. orders.Select(p => new PurchaseOrderRef(
            p.Id, p.Number, p.Status.ToString(), p.WarehouseId, p.SupplierId, p.SentAtUtc, null, p.KitchenApprovedAtUtc, p.CreatedAtUtc,
            p.SentForApprovalAtUtc, AwaitsFinance(p.Status, p.Manual, p.SentForApprovalAtUtc)))];
    }
#pragma warning restore AMS0002

    /// <summary>KL-A3: the same rule as <c>PurchaseOrder.AwaitsFinance</c>, on projected columns.</summary>
    private static bool AwaitsFinance(PurchaseOrderStatus status, bool manual, DateTime? sentForApprovalAtUtc) =>
        status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.KitchenApproved && (manual || sentForApprovalAtUtc is not null);
}
