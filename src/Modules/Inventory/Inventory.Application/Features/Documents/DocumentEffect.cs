using BuildingBlocks;
using Inventory.Contracts.Documents;
using Inventory.Domain.Documents;
using Inventory.Domain.Errors;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Stock;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Documents;

/// <summary>An out-move that asks for more than the balance holds at its turn (stock unit).</summary>
internal sealed record StockShortage(Guid ItemId, Guid WarehouseId, decimal Available, decimal Requested, Guid LineId);

/// <summary>What a plan would do to the balances, or what a finished document did (association_docs#237). One place, so the
/// document's preview and the reason its row shows on a list never differ.</summary>
internal static class DocumentEffect
{
    /// <summary>The plan's moves over these balances, in move order: the balances after them, and each shortage (its move is
    /// left out). Pure; <paramref name="balances"/> is not changed.</summary>
    public static (Dictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> After, IReadOnlyList<StockShortage> Shortages) Simulate(
        DocumentPlan plan, IReadOnlyDictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> balances)
    {
        Dictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> after = [];
        List<StockShortage> shortages = [];
        Dictionary<Guid, decimal> outRates = [];
        foreach (PlannedMove move in plan.Moves)
        {
            (Guid ItemId, Guid WarehouseId) key = (move.ItemId, move.WarehouseId);
            MovingAverage.State before = after.TryGetValue(key, out MovingAverage.State moved) ? moved : balances.GetValueOrDefault(key);
            after[key] = before;
            if (move.Qty >= 0)
            {
                decimal rate = move.TakesOutRate && outRates.TryGetValue(move.LineId, out decimal left) ? left : move.Rate ?? before.Rate;
                after[key] = MovingAverage.In(before, move.Qty, rate).After;
                continue;
            }

            Result<(MovingAverage.State After, decimal ValueDifference)> o = MovingAverage.Out(before, -move.Qty, move.Rate);
            if (o.IsFailure)
            {
                shortages.Add(new StockShortage(move.ItemId, move.WarehouseId, before.Qty, -move.Qty, move.LineId));
                continue;
            }

            outRates[move.LineId] = move.Rate ?? before.Rate;
            after[key] = o.Value.After;
        }

        return (after, shortages);
    }

    /// <summary>The refusal of each shortage, as the submit words it: the item, the warehouse, what is there and what is asked.
    /// Two reads, however many there are.</summary>
    public static async Task<IReadOnlyList<Error>> NameAsync(InventoryDbContext db, IReadOnlyList<StockShortage> shortages, CancellationToken ct)
    {
        if (shortages.Count == 0)
        {
            return [];
        }

        Guid[] itemIds = [.. shortages.Select(s => s.ItemId).Distinct()];
        Guid[] warehouseIds = [.. shortages.Select(s => s.WarehouseId).Distinct()];
        Dictionary<Guid, string> items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code + " " + i.NameAr, ct);
        Dictionary<Guid, string> warehouses = await db.Warehouses.AsNoTracking().Where(w => warehouseIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.NameAr, ct);
        return [.. shortages.Select(s => StockErrors.Insufficient(
            items.GetValueOrDefault(s.ItemId, "?"), warehouses.GetValueOrDefault(s.WarehouseId, "?"), s.Available, s.Requested))];
    }

    /// <summary>association_docs#249: the effect carries the value of the whole balance, so even who may edit the draft is sent the
    /// quantities only, unless they may see the prices of the stock. Every preview leaves through here.</summary>
    public static DocumentPreview For(ICurrentUser user, DocumentPreview preview) => StockPrices.Shown(user)
        ? preview
        : preview with
        {
            Rows = [.. preview.Rows.Select(r => r with { RateBefore = null, RateAfter = null, ValueBefore = null, ValueChange = null, ValueAfter = null })],
            AdjustmentValue = null,
        };

    /// <summary>What a document that is not finished will do, saved or only typed: the balances after its next step, why it cannot take that
    /// step, and which line stands in the way (association_docs#238). The balances are what the lines that can be done do.</summary>
    public static async Task<DocumentPreview> PreviewAsync(InventoryDbContext db, StockDocument doc, IReadOnlyList<StockDocumentItem> lines, CancellationToken ct)
    {
        PlanStage stage = StageOf(doc, await TwoStepTargetsAsync(db, [doc], ct));
        LinePlans plans = await DocumentPosting.PlanLinesAsync(db, new PlanRequest(doc, lines, stage), ct);
        var lineNo = lines.ToDictionary(l => l.Id, l => l.LineNo);
        List<DocumentLineProblem> beside = [.. plans.Refused.Select(r => new DocumentLineProblem(lineNo[r.LineId], r.Why.Code, null, r.Why))];

        Dictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> start =
            await StockPoster.ReadAsync(db, plans.Possible.Moves.Select(m => (m.ItemId, m.WarehouseId)), ct);
        (Dictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> after, IReadOnlyList<StockShortage> shortages) = Simulate(plans.Possible, start);
        IReadOnlyList<Error> named = await NameAsync(db, shortages, ct);
        beside.AddRange(shortages.Zip(named, (s, why) => new DocumentLineProblem(lineNo[s.LineId], why.Code, s.Available, why)));

        // Read again and not taken from the lines: a saved count holds the balance of the moment it was saved.
        Guid? countedIn = doc.DocType == DocType.StockAdjustment ? doc.TargetWarehouseId : null;
        Dictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> counted = countedIn is { } warehouseId
            ? await StockPoster.ReadAsync(db, lines.Select(l => (l.ItemId, warehouseId)), ct)
            : [];

        IReadOnlyList<Error> problems = plans.Whole.IsFailure ? [plans.Whole.Error, .. named] : named;
        List<DocumentPreviewRow> rows = [.. after.Select(b =>
        {
            MovingAverage.State a = start[b.Key];
            MovingAverage.State z = b.Value;
            return new DocumentPreviewRow(b.Key.ItemId, b.Key.WarehouseId, a.Qty, z.Qty - a.Qty, z.Qty, a.Rate, z.Rate, a.Value, z.Value - a.Value, z.Value);
        })];
        return new DocumentPreview(
            problems.Count == 0, rows, [.. problems.Select(e => e.Code)],
            doc.DocType == DocType.StockAdjustment && plans.Whole.IsSuccess ? plans.Whole.Value!.AdjustmentValue : null, problems)
        {
            LineProblems = [.. beside.OrderBy(p => p.LineNo)],
            LineBalances = countedIn is { } at ? [.. lines.Select(l => new DocumentLineBalance(l.LineNo, counted.GetValueOrDefault((l.ItemId, at)).Qty))] : [],
        };
    }

    /// <summary>Why each of these drafts cannot be finished now - the first problem its preview would list; a draft that can is
    /// not in the answer. A fixed number of reads, however many drafts there are.</summary>
#pragma warning disable AMS0002 // the drafts of a list its handler already narrowed with ApplyWarehouseScope
    public static async Task<IReadOnlyDictionary<Guid, Error>> BlocksAsync(InventoryDbContext db, IReadOnlyCollection<Guid> draftIds, CancellationToken ct)
    {
        Dictionary<Guid, Error> blocks = [];
        if (draftIds.Count == 0)
        {
            return blocks;
        }

        List<StockDocument> docs = await db.StockDocuments.AsNoTracking().Where(d => draftIds.Contains(d.Id) && d.Status == DocStatus.Draft).ToListAsync(ct);
        ILookup<Guid, StockDocumentItem> lines = (await db.StockDocumentItems.AsNoTracking().Where(l => draftIds.Contains(l.DocumentId))
            .OrderBy(l => l.DocumentId).ThenBy(l => l.LineNo).ToListAsync(ct)).ToLookup(l => l.DocumentId);
        HashSet<Guid> twoStep = await TwoStepTargetsAsync(db, docs, ct);
        IReadOnlyDictionary<Guid, Result<DocumentPlan>> plans = await DocumentPosting.PlanManyAsync(
            db, [.. docs.Select(d => new PlanRequest(d, [.. lines[d.Id]], StageOf(d, twoStep)))], ct);

        Dictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> balances = await StockPoster.ReadAsync(
            db, plans.Values.Where(p => p.IsSuccess).SelectMany(p => p.Value!.Moves).Select(m => (m.ItemId, m.WarehouseId)), ct);
        List<(Guid DocumentId, StockShortage Shortage)> shortages = [];
        foreach ((Guid id, Result<DocumentPlan> plan) in plans)
        {
            if (plan.IsFailure)
            {
                blocks[id] = plan.Error;
            }
            else if (Simulate(plan.Value!, balances).Shortages is [{ } first, ..])
            {
                shortages.Add((id, first));
            }
        }

        IReadOnlyList<Error> named = await NameAsync(db, [.. shortages.Select(s => s.Shortage)], ct);
        for (int i = 0; i < shortages.Count; i++)
        {
            blocks[shortages[i].DocumentId] = named[i];
        }

        return blocks;
    }

    /// <summary>What a finished document did to each balance, from its own ledger rows: a move after it changes nothing here. In the
    /// order of its lines, a transfer's source before its target. The rows of one balance all go one way, so the last of them is the
    /// one with the most (in) or the least (out).</summary>
    public static async Task<IReadOnlyList<DocumentPreviewRow>> PostedAsync(
        InventoryDbContext db, StockDocument doc, IReadOnlyList<StockDocumentItem> lines, CancellationToken ct)
    {
        VoucherType type = doc.VoucherType;
        List<StockLedgerEntry> entries = await db.StockLedgerEntries.AsNoTracking()
            .Where(e => e.VoucherType == type && e.VoucherId == doc.Id && !e.IsReversal).ToListAsync(ct);
        Dictionary<Guid, int> order = [];
        foreach (StockDocumentItem line in lines)
        {
            order.TryAdd(line.ItemId, line.LineNo);
        }

        return [.. entries.GroupBy(e => (e.ItemId, e.WarehouseId))
            .Select(g =>
            {
                decimal change = g.Sum(e => e.ActualQty);
                decimal valueChange = g.Sum(e => e.StockValueDifference);
                StockLedgerEntry last = change >= 0 ? g.MaxBy(e => e.QtyAfter)! : g.MinBy(e => e.QtyAfter)!;
                decimal qtyBefore = last.QtyAfter - change;
                decimal valueBefore = last.StockValueAfter - valueChange;
                return new DocumentPreviewRow(
                    g.Key.ItemId, g.Key.WarehouseId, qtyBefore, change, last.QtyAfter,
                    qtyBefore != 0 ? MovingAverage.Round(valueBefore / qtyBefore, MovingAverage.RateScale) : last.ValuationRate, last.ValuationRate,
                    valueBefore, valueChange, last.StockValueAfter);
            })
            .OrderBy(r => order.GetValueOrDefault(r.ItemId)).ThenBy(r => r.QtyChange)];
    }
#pragma warning restore AMS0002

    /// <summary>The targets of these transfers whose warehouse asks for a receipt (two steps).</summary>
    public static async Task<HashSet<Guid>> TwoStepTargetsAsync(InventoryDbContext db, IEnumerable<StockDocument> docs, CancellationToken ct) =>
        await TwoStepTargetsAsync(db, [.. docs.Where(d => d.DocType == DocType.StockTransfer).Select(d => d.TargetWarehouseId).OfType<Guid>()], ct);

    public static async Task<HashSet<Guid>> TwoStepTargetsAsync(InventoryDbContext db, IReadOnlyCollection<Guid> targetIds, CancellationToken ct) =>
        targetIds.Count == 0
            ? []
            : [.. await db.Warehouses.AsNoTracking().Where(w => targetIds.Contains(w.Id) && w.RequireReceiving).Select(w => w.Id).ToListAsync(ct)];

    /// <summary>The step a document that is not finished waits for.</summary>
    public static PlanStage StageOf(StockDocument doc, IReadOnlySet<Guid> twoStepTargets) =>
        doc.Status == DocStatus.InTransit ? PlanStage.Receive
        : doc.DocType == DocType.StockTransfer && doc.TargetWarehouseId is { } target && twoStepTargets.Contains(target) ? PlanStage.Dispatch
        : PlanStage.Submit;
}
