using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Lines;

/// <summary>§12.3 for one (line, item): what the line received, took from shared, returned, consumed, wasted, released and
/// lost to a cancelled receipt; <see cref="Retained"/> is what it still holds in its warehouse.</summary>
internal sealed record LineItemBalance(
    Guid LineId, Guid ItemId, decimal Received, decimal FromShared, decimal Returned, decimal Consumed, decimal Wasted, decimal Released,
    decimal ReceiptCancelled)
{
    public decimal Retained => Received + FromShared - Returned - Consumed - Wasted - Released - ReceiptCancelled;
}

/// <summary>One open supply of a line's item: what is still on its way (a transfer not fully received, a purchase not fully
/// received on an open PO).</summary>
internal sealed record LinePending(Guid LineId, Guid ItemId, decimal TransferPending, decimal PurchasePending, bool HasOpenPurchase);

/// <summary>
/// KV2-K6 (BRD §12.3, SU-1, SU-6, plan §C.3): the ONE definition of a line's materials balance, the kitchen's shared stock
/// and what is still on its way. Every read (supply plan, readiness, the store view, the line card, runs) goes through here.
/// <para><b>Shared</b> (KL-A6) = a warehouse's balance − Σ retained of the lines working in it (SU-6). <b>Pending</b> = open material requests of the line:
/// a transfer part not yet received (its ST not cancelled) and a purchase part not yet received while its PO is still open (a
/// PO the outbox has not created yet counts as open).</para>
/// <para><b>AMS0002 (non-handler list):</b> reads lines and material requests by ids a caller already scoped to its kitchen, or
/// the whole of one kitchen the caller passed the gate for (per-method pragmas).</para>
/// </summary>
internal static class LineMaterials
{
#pragma warning disable AMS0002 // ids / kitchen the caller already passed its kitchen gate for
    public static async Task<List<LineItemBalance>> BalancesAsync(KitchenDbContext db, IReadOnlyCollection<Guid> lineIds, CancellationToken ct)
    {
        if (lineIds.Count == 0)
        {
            return [];
        }

        var rows = await db.LineMaterialMovements.AsNoTracking()
            .Where(m => lineIds.Contains(m.LineId))
            .GroupBy(m => new { m.LineId, m.ItemId, m.Kind })
            .Select(g => new { g.Key.LineId, g.Key.ItemId, g.Key.Kind, Qty = g.Sum(m => m.Qty) })
            .ToListAsync(ct);
        return [.. rows.GroupBy(r => (r.LineId, r.ItemId)).Select(g =>
        {
            decimal Q(LineMaterialKind k) => g.Where(x => x.Kind == k).Sum(x => x.Qty);
            return new LineItemBalance(
                g.Key.LineId, g.Key.ItemId, Q(LineMaterialKind.Received), Q(LineMaterialKind.FromShared), Q(LineMaterialKind.Returned),
                Q(LineMaterialKind.Consumed), Q(LineMaterialKind.Wasted), Q(LineMaterialKind.Released), Q(LineMaterialKind.ReceiptCancelled));
        })];
    }

    /// <summary>Σ retained per item over every line that works in <paramref name="warehouseId"/> (KL-A6: what is attributed in
    /// that warehouse - the rest of its stock is shared).</summary>
    public static async Task<Dictionary<Guid, decimal>> AttributedAsync(KitchenDbContext db, Guid warehouseId, CancellationToken ct)
    {
        var rows = await (
                from m in db.LineMaterialMovements
                join l in db.ProductionLines on m.LineId equals l.Id
                where l.WarehouseId == warehouseId
                group m by new { m.LineId, m.ItemId, m.Kind } into g
                select new { g.Key.LineId, g.Key.ItemId, g.Key.Kind, Qty = g.Sum(m => m.Qty) })
            .AsNoTracking().ToListAsync(ct);
        // KV2-RV (22): each line's balance is floored at zero before the lines are added - a line that is short (a cancelled
        // receipt after release) never lends its deficit to another line's attribution.
        return rows.GroupBy(r => (r.LineId, r.ItemId))
            .Select(g => (g.Key.ItemId, Qty: Math.Max(0, g.Sum(r => LineMaterialMovement.SignOf(r.Kind) * r.Qty))))
            .GroupBy(x => x.ItemId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
    }

    /// <summary>KL-A6 (Q10): a warehouse's shared stock per item - its balance less what its lines retain (never below zero).
    /// Shared stock is not reserved: an inventory issue from the same warehouse can take it.</summary>
    public static async Task<Dictionary<Guid, decimal>> SharedAsync(
        KitchenDbContext db, IKitchenStockPosting stock, Guid warehouseId, CancellationToken ct)
    {
        Dictionary<Guid, decimal> attributed = await AttributedAsync(db, warehouseId, ct);
        IReadOnlyList<KitchenStoreBalance> balances = await stock.GetStoreBalancesAsync(warehouseId, null, ct);
        return balances.ToDictionary(b => b.ItemId, b => Math.Max(0, b.Qty - attributed.GetValueOrDefault(b.ItemId)));
    }

    /// <summary>The open supplies of the given lines (transfer and purchase parts still to arrive).</summary>
    public static async Task<List<LinePending>> PendingAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, IReadOnlyCollection<Guid> lineIds, CancellationToken ct)
    {
        if (lineIds.Count == 0)
        {
            return [];
        }

        var rows = await (
                from r in db.MaterialRequests
                join l in db.MaterialRequestLines on r.Id equals l.RequestId
                where r.LineId != null && lineIds.Contains(r.LineId.Value)
                    && (r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled)
                select new { LineId = r.LineId!.Value, r.TransferDocumentId, r.PurchaseOrderId, l.ItemId, l.RequestedQty, l.ReceivedQty, l.PurchaseQty, l.PurchaseReceivedQty, l.PurchaseNotOrderedQty })
            .AsNoTracking().ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        // KV2-RV (16): a transfer is on its way only while it is a Draft or in transit - once received (short or not) or
        // cancelled, its unreceived part is transit loss or gone, never "coming".
        HashSet<Guid> openTransfers = [.. (await stock.GetDocumentsAsync([.. rows.Where(r => r.TransferDocumentId != null).Select(r => r.TransferDocumentId!.Value).Distinct()], ct))
            .Where(d => d.Status is "Draft" or "InTransit").Select(d => d.DocumentId)];
        List<Guid> poIds = [.. rows.Where(r => r.PurchaseOrderId != null).Select(r => r.PurchaseOrderId!.Value).Distinct()];
        var poStatus = (await purchaseOrders.GetAsync(poIds, ct)).ToDictionary(p => p.Id, p => p.Status);
        bool PurchaseOpen(Guid? id) => id is { } po && (!poStatus.TryGetValue(po, out string? s) || PurchaseOrderStatuses.IsOpen(s));

        // KPW (owner decision 3): a PO's lines can change while it is a Draft, so what is on its way for a (PO, item) is capped by
        // what the PO still orders - shared out over every open request on it (all lines, not only these) by request number.
        Dictionary<(Guid Line, Guid Po, Guid Item), decimal> purchasePending = [];
        List<Guid> livePos = [.. poIds.Where(id => poStatus.ContainsKey(id) && PurchaseOpen(id))];
        if (livePos.Count > 0)
        {
            var totals = (await purchaseOrders.GetItemTotalsAsync(livePos, ct)).ToDictionary(t => (t.PurchaseOrderId, t.ItemId), t => Math.Max(0, t.Ordered - t.Received));
            var buyers = await (
                    from r in db.MaterialRequests
                    join l in db.MaterialRequestLines on r.Id equals l.RequestId
                    where r.PurchaseOrderId != null && livePos.Contains(r.PurchaseOrderId.Value)
                        && (r.Status == MaterialRequestStatus.Submitted || r.Status == MaterialRequestStatus.PartiallyFulfilled)
                    orderby r.Number, l.Id
                    select new { Po = r.PurchaseOrderId!.Value, r.LineId, l.ItemId, Open = l.PurchaseQty - l.PurchaseReceivedQty - l.PurchaseNotOrderedQty })
                .AsNoTracking().ToListAsync(ct);
            foreach (var group in buyers.GroupBy(b => (b.Po, b.ItemId)))
            {
                decimal left = totals.GetValueOrDefault(group.Key);
                foreach (var b in group)
                {
                    decimal take = Math.Min(Math.Max(0, b.Open), left);
                    left -= take;
                    if (b.LineId is { } line && lineIds.Contains(line))
                    {
                        purchasePending[(line, group.Key.Po, group.Key.ItemId)] = purchasePending.GetValueOrDefault((line, group.Key.Po, group.Key.ItemId)) + take;
                    }
                }
            }
        }

        decimal PurchasePending(Guid lineId, Guid? po, Guid itemId, decimal open) => po is not { } id || !PurchaseOpen(id)
            ? 0
            : poStatus.ContainsKey(id) ? purchasePending.GetValueOrDefault((lineId, id, itemId)) : Math.Max(0, open);

        return [.. rows.GroupBy(r => (r.LineId, r.ItemId)).Select(g =>
        {
            decimal purchase = g.Where(r => r.PurchaseOrderId != null).GroupBy(r => r.PurchaseOrderId)
                .Sum(p => PurchasePending(g.Key.LineId, p.Key, g.Key.ItemId, p.Sum(r => r.PurchaseQty - r.PurchaseReceivedQty - r.PurchaseNotOrderedQty)));
            return new LinePending(
                g.Key.LineId,
                g.Key.ItemId,
                g.Where(r => r.TransferDocumentId is { } t && openTransfers.Contains(t)).Sum(r => Math.Max(0, r.RequestedQty - r.ReceivedQty)),
                purchase,
                purchase > 0);
        })];
    }

    /// <summary>The kitchen's other approved, open lines (FIFO by approval) - competing claims on shared stock.</summary>
    public static Task<List<ProductionLine>> OpenApprovedLinesAsync(KitchenDbContext db, CancellationToken ct) =>
        db.ProductionLines.AsNoTracking()
            .Where(l => l.ApprovedAtUtc != null
                && l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort && l.Status != ProductionLineStatus.Cancelled)
            .OrderBy(l => l.ApprovedAtUtc).ThenBy(l => l.Id)
            .ToListAsync(ct);

    public static Task<List<ProductionLineIngredient>> IngredientsAsync(KitchenDbContext db, IReadOnlyCollection<Guid> lineIds, CancellationToken ct) =>
        db.ProductionLineIngredients.AsNoTracking().Where(i => lineIds.Contains(i.LineId)).ToListAsync(ct);
#pragma warning restore AMS0002
}
