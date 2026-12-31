using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;

namespace Kitchen.Infrastructure.Lines;

/// <summary>One item of a line's supply picture (stock units).</summary>
internal sealed record LineItemSupply(
    Guid ItemId, decimal Required, decimal Consumed, decimal Retained, decimal Pending, decimal Deficit, decimal FreeShared, decimal FromShared,
    decimal Need)
{
    /// <summary>Everything still needed is either retained or can be taken from shared stock now.</summary>
    public bool Covered => Deficit <= FreeShared;
}

/// <summary>The supply picture of one line: its items, whether it can start, and whether a purchase is still open for it.</summary>
internal sealed record LineSupplyState(Guid LineId, IReadOnlyList<LineItemSupply> Items, bool HasOpenPurchase)
{
    public bool Covered => Items.All(i => i.Covered);

    /// <summary>Something is neither in the store nor on its way.</summary>
    public bool HasToBuy => Items.Any(i => i.Need > 0);
}

/// <summary>
/// KV2-K6 (BRD SU-1, SU-5, SU-6, PQ-6, plan §C.3): the ONE allocation of shared stock among the open approved lines (FIFO by
/// approval; KL-A6: each line draws only on its own warehouse) and the line statuses that follow from it.
/// <list type="bullet">
/// <item>Deficit = required − consumed − retained; a line takes shared stock for its deficit in approval order - fully when it
/// is covered (it can start), else only for what its open supplies won't bring.</item>
/// <item>Need (what a new material request must still ask for) = max(0, deficit − pending − the shared stock it gets).</item>
/// <item>Status of an approved line with no run: Ready when covered; AwaitingPurchase when a purchase is open for it;
/// MaterialsRejected when its last request was rejected and nothing is on its way; else AwaitingMaterials. A line with runs
/// keeps its own status (PartiallyProduced / ToClose - the run decides).</item>
/// </list>
/// <para>Readiness lock: <see cref="RefreshAsync"/> runs only under a caller that holds <see cref="KitchenReadinessLock"/> for
/// the kitchen (check-readiness-lock lists it as a trigger).</para>
/// <para><b>AMS0002 (non-handler list):</b> one kitchen the caller already passed its kitchen gate for.</para>
/// </summary>
internal static class LineReadiness
{
    /// <summary>The supply picture of every open approved line of the kitchen, plus <paramref name="extras"/> (lines not
    /// approved yet, each planned from its own requirement) taken last, in the given order (KD-1).</summary>
    public static async Task<Dictionary<Guid, LineSupplyState>> AllocateAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders,
        IReadOnlyList<(Guid LineId, Guid WarehouseId, IReadOnlyDictionary<Guid, decimal> Requirement)>? extras, CancellationToken ct)
    {
        List<ProductionLine> lines = await LineMaterials.OpenApprovedLinesAsync(db, ct);
        List<Guid> ids = [.. lines.Select(l => l.Id)];
        // KL-A6: every line draws on its own warehouse's shared stock.
        var warehouseOf = lines.ToDictionary(l => l.Id, l => l.WarehouseId);
        foreach ((Guid x, Guid w, _) in extras ?? [])
        {
            if (!ids.Contains(x))
            {
                ids.Add(x);
            }

            warehouseOf[x] = w;
        }

        var required = (await LineMaterials.IngredientsAsync(db, ids, ct))
            .GroupBy(i => i.LineId)
            .ToDictionary(g => g.Key, g => g.GroupBy(i => i.ItemId).ToDictionary(i => i.Key, i => i.Sum(r => r.PlannedTotal)));
        foreach ((Guid e, _, IReadOnlyDictionary<Guid, decimal> extraRequirement) in extras ?? [])
        {
            if (!required.ContainsKey(e))
            {
                required[e] = new Dictionary<Guid, decimal>(extraRequirement);
            }
        }

        Dictionary<(Guid, Guid), LineItemBalance> balances = (await LineMaterials.BalancesAsync(db, ids, ct)).ToDictionary(b => (b.LineId, b.ItemId));
        List<LinePending> pendingRows = await LineMaterials.PendingAsync(db, stock, purchaseOrders, ids, ct);
        Dictionary<(Guid, Guid), LinePending> pending = pendingRows.ToDictionary(p => (p.LineId, p.ItemId));
        Dictionary<Guid, Dictionary<Guid, decimal>> sharedByWarehouse = [];

        Dictionary<Guid, LineSupplyState> result = [];
        foreach (Guid lineId in ids)
        {
            Dictionary<Guid, decimal> req = required.GetValueOrDefault(lineId) ?? [];
            Dictionary<Guid, decimal> shared = [];
            if (warehouseOf.GetValueOrDefault(lineId) is { } warehouseId)
            {
                if (!sharedByWarehouse.TryGetValue(warehouseId, out Dictionary<Guid, decimal>? s))
                {
                    s = await LineMaterials.SharedAsync(db, stock, warehouseId, ct);
                    sharedByWarehouse[warehouseId] = s;
                }

                shared = s;
            }

            List<LineItemSupply> items = [];
            foreach ((Guid item, decimal r) in req)
            {
                LineItemBalance? b = balances.GetValueOrDefault((lineId, item));
                decimal consumed = b?.Consumed ?? 0;
                decimal retained = Math.Max(0, b?.Retained ?? 0);
                LinePending? p = pending.GetValueOrDefault((lineId, item));
                decimal pend = (p?.TransferPending ?? 0) + (p?.PurchasePending ?? 0);
                decimal deficit = Math.Max(0, r - consumed - retained);
                decimal free = shared.GetValueOrDefault(item);
                items.Add(new LineItemSupply(item, r, consumed, retained, pend, deficit, free, 0, 0));
            }

            bool covered = items.All(i => i.Covered);
            List<LineItemSupply> final = [];
            foreach (LineItemSupply i in items)
            {
                decimal take = covered ? i.Deficit : Math.Min(i.FreeShared, Math.Max(0, i.Deficit - i.Pending));
                shared[i.ItemId] = Math.Max(0, i.FreeShared - take);
                final.Add(i with { FromShared = take, Need = Math.Max(0, i.Deficit - i.Pending - take) });
            }

            result[lineId] = new LineSupplyState(lineId, final, pendingRows.Any(p => p.LineId == lineId && p.HasOpenPurchase));
        }

        return result;
    }

    /// <summary>Re-derives the status of every open approved line of the kitchen that has not started yet (SU-5). A line whose purchase was
    /// cut short, and which has nothing left to buy, is over it (association_docs#301). Does not save.</summary>
    public static async Task RefreshAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        Dictionary<Guid, LineSupplyState> states = await AllocateAsync(db, stock, purchaseOrders, null, ct);
        List<Guid> ids = [.. states.Keys];
        // KPW (2026-12-02): readiness writes only Ready or AwaitingMaterials; a line the cook started (InProduction) is left alone.
        List<ProductionLine> lines = await db.ProductionLines
            .Where(l => ids.Contains(l.Id) && l.RunCount == 0 && l.Status != ProductionLineStatus.InProduction)
            .ToListAsync(ct);
        foreach (ProductionLine line in lines)
        {
            line.ChangeStatus(states[line.Id].Covered ? ProductionLineStatus.Ready : ProductionLineStatus.AwaitingMaterials, null, bySystem: true);
            if (!states[line.Id].HasToBuy)
            {
                line.ClearPurchaseCutShort();
            }
        }
    }
}
