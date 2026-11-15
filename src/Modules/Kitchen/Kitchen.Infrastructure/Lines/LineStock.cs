using Inventory.Contracts.Kitchen;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using SharedKernel;

namespace Kitchen.Infrastructure.Lines;

/// <summary>One item a kitchen document takes out of the store: consumed (a run's SI) and wasted (an SA).</summary>
internal sealed record LineTake(Guid ItemId, decimal Consumed, decimal Wasted);

/// <summary>What a take posted: the SI and SA, and per item the V3 rate, the consumed / wasted value and what came from shared.</summary>
internal sealed record LineTakeResult(
    KitchenPostedDoc? Issue, KitchenPostedDoc? Waste, IReadOnlyDictionary<Guid, decimal> Rates, IReadOnlyDictionary<Guid, decimal> ConsumedValue,
    IReadOnlyDictionary<Guid, decimal> WasteValue, IReadOnlyDictionary<Guid, decimal> FromShared);

/// <summary>
/// KV2-K7 (BRD PR-3, KM-2..KM-5, SU-6, plan §C.3): the ONE way kitchen stock leaves the store against a line or the shared stock -
/// a line uses its retained (attributed) stock first, then shared stock (<c>FromShared</c>); consumption is an SI and waste an SA
/// through <c>IKitchenStockPosting</c> (one transaction with the kitchen); every quantity becomes a <c>LineMaterialMovement</c> at
/// the V3 rate the posting used. A general (line-less) take or return uses shared stock only. Runs only under a caller that took
/// the readiness lock.
/// </summary>
internal static class LineStock
{
    /// <summary>Per item: what the line retains (0 without a line) and the store's shared stock.</summary>
    public static async Task<Dictionary<Guid, (decimal Retained, decimal Shared)>> AvailableAsync(
        KitchenDbContext db, IKitchenStockPosting stock, Guid kitchenId, Guid storeWarehouseId, Guid? lineId, CancellationToken ct)
    {
        Dictionary<Guid, decimal> shared = await LineMaterials.SharedAsync(db, stock, kitchenId, storeWarehouseId, ct);
        Dictionary<Guid, decimal> retained = lineId is { } l
            ? (await LineMaterials.BalancesAsync(db, [l], ct)).ToDictionary(b => b.ItemId, b => Math.Max(0, b.Retained))
            : [];
        return retained.Keys.Union(shared.Keys).ToDictionary(i => i, i => (retained.GetValueOrDefault(i), shared.GetValueOrDefault(i)));
    }

    /// <summary>Checks every item first (all or nothing), then posts the SI (consumed) and the SA (wasted) and stages the movements.
    /// <paramref name="sharedOnly"/>: a general document (no line) - the shared stock is the only source.</summary>
    public static async Task<Result<LineTakeResult>> TakeAsync(
        KitchenDbContext db, IKitchenStockPosting stock, Guid kitchenId, Guid storeWarehouseId, ProductionLine? line, IReadOnlyList<LineTake> takes,
        string wasteReason, KitchenDocRef reference, string sourceType, Guid sourceId, DateTime nowUtc, CancellationToken ct)
    {
        // KV2-RV (19): quantities are the store's precision (3 dp) before anything is checked or posted; a line that rounds to
        // nothing moves nothing.
        takes = [.. takes.Select(t => t with { Consumed = Math.Round(t.Consumed, 3, MidpointRounding.AwayFromZero), Wasted = Math.Round(t.Wasted, 3, MidpointRounding.AwayFromZero) })
            .Where(t => t.Consumed > 0 || t.Wasted > 0)];
        Dictionary<Guid, (decimal Retained, decimal Shared)> available = await AvailableAsync(db, stock, kitchenId, storeWarehouseId, line?.Id, ct);
        var names = (await stock.GetItemsAsync([.. takes.Select(t => t.ItemId)], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        Dictionary<Guid, decimal> fromShared = [];
        foreach (LineTake t in takes)
        {
            (decimal retained, decimal shared) = available.GetValueOrDefault(t.ItemId);
            decimal need = t.Consumed + t.Wasted;
            if (need > retained + shared)
            {
                return RunErrors.ExceedsAvailable with { Args = [names.GetValueOrDefault(t.ItemId, "?"), Fmt(need), Fmt(retained + shared)] };
            }

            fromShared[t.ItemId] = Math.Max(0, need - retained);
        }

        Result<KitchenPostedDoc>? issue = null;
        List<KitchenStockLine> consumed = [.. takes.Where(t => t.Consumed > 0).Select(t => new KitchenStockLine(t.ItemId, t.Consumed))];
        if (consumed.Count > 0)
        {
            issue = await stock.PostConsumptionAsync(db, storeWarehouseId, consumed, reference, ct);
            if (issue.IsFailure)
            {
                return issue.Error;
            }
        }

        Result<KitchenPostedDoc>? waste = null;
        List<KitchenStockLine> wasted = [.. takes.Where(t => t.Wasted > 0).Select(t => new KitchenStockLine(t.ItemId, t.Wasted))];
        if (wasted.Count > 0)
        {
            waste = await stock.PostWasteAsync(db, storeWarehouseId, wasted, wasteReason, reference with { ExternalRefType = reference.ExternalRefType + "Waste" }, ct);
            if (waste.IsFailure)
            {
                return waste.Error;
            }
        }

        Dictionary<Guid, decimal> consumedValue = issue?.Value!.Lines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Value)) ?? [];
        Dictionary<Guid, decimal> wasteValue = waste?.Value!.Lines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Value)) ?? [];
        var rates = (issue?.Value!.Lines ?? []).Concat(waste?.Value!.Lines ?? [])
            .GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.First().Rate);

        if (line is not null)
        {
            foreach (LineTake t in takes)
            {
                decimal rate = rates.GetValueOrDefault(t.ItemId);
                Add(db, line, t.ItemId, LineMaterialKind.FromShared, fromShared[t.ItemId], fromShared[t.ItemId] * rate, null, null, sourceType, sourceId, nowUtc);
                Add(db, line, t.ItemId, LineMaterialKind.Consumed, t.Consumed, consumedValue.GetValueOrDefault(t.ItemId), issue?.Value!.DocumentId,
                    issue?.Value!.Number, sourceType, sourceId, nowUtc);
                Add(db, line, t.ItemId, LineMaterialKind.Wasted, t.Wasted, wasteValue.GetValueOrDefault(t.ItemId), waste?.Value!.DocumentId,
                    waste?.Value!.Number, sourceType, sourceId, nowUtc);
            }
        }

        return new LineTakeResult(issue?.Value, waste?.Value, rates, consumedValue, wasteValue, fromShared);
    }

    /// <summary>Stages one movement (nothing for a zero quantity).</summary>
    public static void Add(
        KitchenDbContext db, ProductionLine line, Guid itemId, LineMaterialKind kind, decimal qty, decimal value, Guid? docId, string? docNumber,
        string sourceType, Guid sourceId, DateTime nowUtc)
    {
        if (qty <= 0)
        {
            return;
        }

        db.LineMaterialMovements.Add(LineMaterialMovement.Create(line.Id, line.KitchenId, itemId, kind, qty, value, docId, docNumber, sourceType, sourceId, nowUtc).Value!);
    }

    public static string Fmt(decimal q) => q.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}
