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
/// KV2-K7 (BRD §9.1 "Closing a line", KM-5): a line's status after a run, the disposition of what it still retains when it ends
/// (retain → <c>Released</c> to shared stock; return → a KM-2a transfer per target warehouse; waste → a confirmed write-off of the
/// line), and the frozen card (<see cref="LineSnapshot"/>) once it is Produced or ClosedShort. Runs only under a caller that took
/// the readiness lock.
/// </summary>
internal static class LineClosing
{
    public const string Retain = "Retain";
    public const string Return = "Return";
    public const string Waste = "Waste";

    /// <summary>After a run: under plan → PartiallyProduced; plan reached with nothing retained → Produced (frozen); plan reached with
    /// materials still retained → ToClose (close-out decides). Saves.</summary>
    public static async Task AfterProductionAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, DateTime nowUtc,
        CancellationToken ct)
    {
        if (line.ProducedServings < line.PlannedServings)
        {
            line.ChangeStatus(ProductionLineStatus.PartiallyProduced, null, bySystem: true);
            return;
        }

        bool retains = (await LineMaterials.BalancesAsync(db, [line.Id], ct)).Any(b => b.Retained > 0);
        if (retains)
        {
            line.ChangeStatus(ProductionLineStatus.ToClose, null, bySystem: true);
            return;
        }

        line.MarkProduced(nowUtc, bySystem: true);
        await FreezeAsync(db, kitchenContext, stock, purchaseOrders, line, nowUtc, ct);
    }

#pragma warning disable AMS0002 // stages documents for a line the caller already loaded through its kitchen gate
    /// <summary>KM-5: applies the dispositions to every retained item (an item not named is retained). Stages and posts; the
    /// caller saves.</summary>
    public static async Task<Result> DisposeAsync(
        KitchenDbContext db, IKitchenStockPosting stock, ProductionLine line, IReadOnlyList<LineDisposition>? dispositions, Guid? employeeId, DateTime nowUtc,
        CancellationToken ct)
    {
        KitchenStoreInfo? store = await stock.GetStoreAsync(line.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        var chosen = (dispositions ?? []).GroupBy(d => d.ItemId).ToDictionary(g => g.Key, g => g.Last());
        if (chosen.Values.Any(d => d.Action is not (Retain or Return or Waste) || d.Action == Return && d.TargetWarehouseId is null))
        {
            return DomainErrors.ValueInvalid;
        }

        List<LineItemBalance> retained = [.. (await LineMaterials.BalancesAsync(db, [line.Id], ct)).Where(b => b.Retained > 0)];
        IReadOnlyDictionary<Guid, decimal> rates = await stock.GetRatesAsync(store.WarehouseId, [.. retained.Select(b => b.ItemId)], ct);
        foreach (LineItemBalance b in retained.Where(b => chosen.GetValueOrDefault(b.ItemId)?.Action is null or Retain))
        {
            LineStock.Add(db, line, b.ItemId, LineMaterialKind.Released, b.Retained, b.Retained * rates.GetValueOrDefault(b.ItemId), null, null, nameof(ProductionLine), line.Id, nowUtc);
        }

        foreach (IGrouping<Guid, LineItemBalance> target in retained.Where(b => chosen.GetValueOrDefault(b.ItemId)?.Action == Return)
                     .GroupBy(b => chosen[b.ItemId].TargetWarehouseId!.Value))
        {
            Result returned = await ReturnAsync(db, stock, store.WarehouseId, line.KitchenId, line.SeasonId, line, target.Key, "تصفية مواد البند " + line.Number,
                [.. target.Select(b => new MaterialQtyInput(b.ItemId, b.Retained))], employeeId, nowUtc, ct);
            if (returned.IsFailure)
            {
                return returned;
            }
        }

        List<LineItemBalance> waste = [.. retained.Where(b => chosen.GetValueOrDefault(b.ItemId)?.Action == Waste)];
        if (waste.Count > 0)
        {
            Result<MaterialWriteOff> wo = MaterialWriteOff.Create(
                await DocumentNumbering.NextAsync(db, "kmw_number_seq", "KMW", 6, ct), line.KitchenId, line.SeasonId, line.Id, MaterialWriteOffReason.Other,
                "تصفية مواد البند " + line.Number);
            if (wo.IsFailure)
            {
                return wo.Error;
            }

            db.MaterialWriteOffs.Add(wo.Value!);
            Result posted = await WriteOffAsync(db, stock, store.WarehouseId, wo.Value!, line, [.. waste.Select(b => new MaterialQtyInput(b.ItemId, b.Retained))], employeeId, nowUtc, ct);
            if (posted.IsFailure)
            {
                return posted;
            }
        }

        return Result.Success();
    }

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
