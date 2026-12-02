using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Returns;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Lines;

/// <summary>
/// KV2-K7 (BRD §9.1, KM-2/KM-4): a return transfer, a write-off and the frozen card (<see cref="LineSnapshot"/>) once a line is
/// Produced. KPW: a finished line keeps what is left until «إرجاع للمخزن»; nothing is disposed of automatically. Runs only under
/// a caller that took the readiness lock.
/// </summary>
internal static class LineClosing
{
#pragma warning disable AMS0002 // stages documents for a line the caller already loaded through its kitchen gate
    /// <summary>KM-2: a confirmed return transfer (KM-2a with a line, KM-2b without) - its lines, the transfer, the movements.</summary>
    public static async Task<Result<KitchenReturn>> ReturnAsync(
        KitchenDbContext db, IKitchenStockPosting stock, Guid storeWarehouseId, Guid kitchenId, Guid seasonId, ProductionLine? line, Guid targetWarehouseId,
        string? reason, IReadOnlyList<MaterialQtyInput> lines, Guid? employeeId, DateTime nowUtc, CancellationToken ct)
    {
        if (targetWarehouseId == storeWarehouseId)
        {
            return SupplyErrors.SourceIsStore;
        }

        Result<KitchenReturn> created = KitchenReturn.Create(
            await DocumentNumbering.NextAsync(db, "krt_number_seq", "KRT", 6, ct), kitchenId, seasonId, line?.Id, targetWarehouseId, reason);
        if (created.IsFailure)
        {
            return created;
        }

        KitchenReturn ret = created.Value!;
        db.KitchenReturns.Add(ret);
        Result<KitchenPostedDoc> doc = await stock.PostReturnAsync(
            db, storeWarehouseId, targetWarehouseId, [.. lines.Select(l => new KitchenStockLine(l.ItemId, l.Qty))],
            new KitchenDocRef(kitchenId, seasonId, line?.RequestId, line?.Id, "KitchenReturn", ret.Id, ret.Number), ct);
        if (doc.IsFailure)
        {
            return doc.Error;
        }

        foreach (KitchenPostedLine posted in doc.Value!.Lines)
        {
            KitchenReturnLine row = KitchenReturnLine.Create(ret.Id, posted.ItemId, posted.SentQty ?? posted.Qty).Value!;
            row.SetValue((posted.SentQty ?? posted.Qty) * posted.Rate);
            db.KitchenReturnLines.Add(row);
            if (line is not null)
            {
                LineStock.Add(db, line, posted.ItemId, LineMaterialKind.Returned, posted.SentQty ?? posted.Qty, (posted.SentQty ?? posted.Qty) * posted.Rate,
                    doc.Value.DocumentId, doc.Value.Number, nameof(KitchenReturn), ret.Id, nowUtc);
            }
        }

        Result confirmed = ret.Confirm(doc.Value.DocumentId, doc.Value.Number, employeeId, nowUtc);
        return confirmed.IsFailure ? confirmed.Error : ret;
    }

#pragma warning restore AMS0002

    /// <summary>KM-4: a write-off's SA and, with a line, its <c>Wasted</c> movements (retained first, then shared).</summary>
    public static async Task<Result> WriteOffAsync(
        KitchenDbContext db, IKitchenStockPosting stock, Guid storeWarehouseId, MaterialWriteOff wo, ProductionLine? line, IReadOnlyList<MaterialQtyInput> lines,
        Guid? employeeId, DateTime nowUtc, CancellationToken ct)
    {
        Result<LineTakeResult> taken = await LineStock.TakeAsync(
            db, stock, wo.KitchenId, storeWarehouseId, line, [.. lines.Select(l => new LineTake(l.ItemId, 0, l.Qty))], "شطب مواد " + wo.Number,
            new KitchenDocRef(wo.KitchenId, wo.SeasonId, line?.RequestId, line?.Id, "KitchenWriteOff", wo.Id, wo.Number), nameof(MaterialWriteOff), wo.Id, nowUtc, ct);
        if (taken.IsFailure)
        {
            return taken.Error;
        }

        foreach (MaterialQtyInput l in lines)
        {
            MaterialWriteOffLine row = MaterialWriteOffLine.Create(wo.Id, l.ItemId, l.Qty).Value!;
            row.SetValue(taken.Value!.WasteValue.GetValueOrDefault(l.ItemId));
            db.MaterialWriteOffLines.Add(row);
        }

        return wo.Confirm(taken.Value!.Waste!.DocumentId, taken.Value.Waste.Number, employeeId, nowUtc);
    }

    /// <summary>Freezes the card of a line that just closed (Produced / ClosedShort). Saves first so the card reads the final state.</summary>
    public static async Task FreezeAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, DateTime nowUtc,
        CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        ProductionLineCard? card = await LineCardBuilder.BuildAsync(db, kitchenContext, stock, purchaseOrders, line.Id, ct);
        if (card is not null && !await db.LineSnapshots.AnyAsync(s => s.LineId == line.Id, ct))
        {
            db.LineSnapshots.Add(LineSnapshot.Freeze(line.Id, LineCardBuilder.Serialize(card), nowUtc));
        }

        // KD-5: the request's cost sheet freezes with its last line.
        await db.SaveChangesAsync(ct);
        await Production.RequestCostSheets.TryFreezeAsync(db, stock, line.RequestId, nowUtc, ct);
    }
}
