using BuildingBlocks.Outbox;
using Inventory.Application.Features.Purchasing;
using Inventory.Contracts;
using Inventory.Domain.Attachments;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Lendings;
using Inventory.Infrastructure.Settings;
using Inventory.Infrastructure.Stock;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts.Events;

namespace Inventory.Application.Features.Documents;

/// <summary>One document to plan: its lines, in order, and the step it is at.</summary>
internal sealed record PlanRequest(StockDocument Doc, IReadOnlyList<StockDocumentItem> Lines, PlanStage Stage, bool AllowOpeningOverHistory = false);

/// <summary>A document line by line: its plan (or the first rule it breaks), what its possible lines do (no move when none
/// is), and the lines that are not.</summary>
internal sealed record LinePlans(Result<DocumentPlan> Whole, DocumentPlan Possible, IReadOnlyList<(Guid LineId, Error Why)> Refused);

/// <summary>What the plans of some documents read, once for all of them.</summary>
internal sealed record PlanFacts(
    IReadOnlyDictionary<Guid, PlanItem> Items, IReadOnlyDictionary<Guid, bool> Fractions, IReadOnlySet<(Guid ItemId, Guid WarehouseId)> History,
    IReadOnlyDictionary<Guid, Dictionary<Guid, ReturnSource>> ReturnSources, IReadOnlyDictionary<Guid, decimal> DispatchRates,
    IReadOnlyDictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> Balances, IReadOnlySet<Guid> TwoStepTargets);

/// <summary>
/// INV3 (plan P3): the one place a document becomes stock movement - submit, dispatch, receive and cancel. Each runs in the
/// command's ambient transaction: plan (<see cref="StockDocumentPlanner"/>) → post (<see cref="StockPoster"/>) → lines get
/// their valuation → lending units, purchase order and events → status. Any failure returns before the status changes,
/// and the decorator rolls the whole transaction back.
/// </summary>
internal static class DocumentPosting
{
#pragma warning disable AMS0002 // the document's own items and ledger rows; every caller loaded the document through DocumentLoad (write gate)
    public static async Task<Result<DocumentPlan>> PlanAsync(
        DocumentServices s, StockDocument doc, IReadOnlyList<StockDocumentItem> lines, PlanStage stage, CancellationToken ct,
        bool allowOpeningOverHistory = false) =>
        (await PlanManyAsync(s.Db, [new PlanRequest(doc, lines, stage, allowOpeningOverHistory)], ct))[doc.Id];

    /// <summary>The plan of each document, or the first rule it breaks. The facts are read once for all of them, so a list asks the
    /// database a fixed number of times.</summary>
    public static async Task<IReadOnlyDictionary<Guid, Result<DocumentPlan>>> PlanManyAsync(
        InventoryDbContext db, IReadOnlyList<PlanRequest> requests, CancellationToken ct)
    {
        PlanFacts facts = await FactsAsync(db, requests, ct);
        return requests.ToDictionary(r => r.Doc.Id, r => Plan(r, facts));
    }

    /// <summary>association_docs#238: the plan of one document, which of its lines break a rule by themselves, and the plan of the others.
    /// A line that was not counted yet is no fault.</summary>
    public static async Task<LinePlans> PlanLinesAsync(InventoryDbContext db, PlanRequest request, CancellationToken ct)
    {
        PlanFacts facts = await FactsAsync(db, [request], ct);
        Result<DocumentPlan> whole = Plan(request, facts);
        if (whole.IsSuccess)
        {
            return new LinePlans(whole, whole.Value!, []);
        }

        List<(Guid LineId, Error Why)> refused = [];
        List<StockDocumentItem> others = [];
        foreach (StockDocumentItem line in request.Lines.Where(l => request.Doc.DocType != DocType.StockAdjustment || l.CountedQty is not null))
        {
            Result<DocumentPlan> alone = Plan(request with { Lines = [line] }, facts);
            if (alone.IsFailure)
            {
                refused.Add((line.Id, alone.Error));
            }
            else
            {
                others.Add(line);
            }
        }

        Result<DocumentPlan> possible = Plan(request with { Lines = others }, facts);
        return new LinePlans(whole, possible.IsSuccess ? possible.Value! : new DocumentPlan([], new Dictionary<Guid, decimal>(), 0), refused);
    }

    private static async Task<PlanFacts> FactsAsync(InventoryDbContext db, IReadOnlyList<PlanRequest> requests, CancellationToken ct)
    {
        Guid[] itemIds = [.. requests.SelectMany(r => r.Lines).Select(l => l.ItemId).Distinct()];
        Dictionary<Guid, PlanItem> items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Join(db.UnitsOfMeasure, i => i.StockUomId, u => u.Id, (i, u) => new PlanItem(i.Id, i.IsTemplate, i.IsLendable, i.IsActive, u.AllowsFractions))
            .ToDictionaryAsync(i => i.ItemId, ct);
        Guid[] uomIds = [.. requests.SelectMany(r => r.Lines).Select(l => l.UomId).Distinct()];
        Dictionary<Guid, bool> fractions = await db.UnitsOfMeasure.AsNoTracking().Where(u => uomIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.AllowsFractions, ct);

        // INV3-W AF-6: the lending register (a thin OB) adds devices to an item that already has units in the warehouse.
        HashSet<(Guid ItemId, Guid WarehouseId)> history = await HistoryAsync(
            db, [.. requests.Where(r => r.Doc.DocType == DocType.OpeningBalance && !r.AllowOpeningOverHistory)], ct);
        IReadOnlyDictionary<Guid, Dictionary<Guid, ReturnSource>> returnSources = await ReturnSourcesAsync(db, [.. requests.Select(r => r.Doc).Where(d => d.IsReturn)], ct);

        Guid[] receiving = [.. requests.Where(r => r.Stage == PlanStage.Receive).Select(r => r.Doc.Id)];
        Dictionary<Guid, decimal> dispatchRates = receiving.Length > 0
            ? (await db.StockLedgerEntries.Where(e => e.VoucherType == VoucherType.StockTransfer && receiving.Contains(e.VoucherId) && e.ActualQty < 0 && !e.IsReversal && e.VoucherLineId != null)
                    .Select(e => new { LineId = e.VoucherLineId!.Value, e.ActualQty, e.StockValueDifference }).ToListAsync(ct))
                .ToDictionary(e => e.LineId, e => MovingAverage.Round(e.StockValueDifference / e.ActualQty, MovingAverage.RateScale))
            : [];

        List<(Guid, Guid)> counted = [.. requests.Where(r => r.Doc.DocType == DocType.StockAdjustment).SelectMany(r => r.Lines.Select(l => (l.ItemId, r.Doc.TargetWarehouseId!.Value)))];
        Dictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> balances = counted.Count > 0 ? await StockPoster.ReadAsync(db, counted, ct) : [];

        HashSet<Guid> twoStep = await DocumentEffect.TwoStepTargetsAsync(db, requests.Select(r => r.Doc), ct);
        return new PlanFacts(items, fractions, history, returnSources, dispatchRates, balances, twoStep);
    }

    private static Result<DocumentPlan> Plan(PlanRequest request, PlanFacts facts)
    {
        StockDocument doc = request.Doc;
        bool twoStep = doc.DocType == DocType.StockTransfer && doc.TargetWarehouseId is { } target && facts.TwoStepTargets.Contains(target);
        HashSet<Guid> withHistory = doc.DocType == DocType.OpeningBalance && !request.AllowOpeningOverHistory
            ? [.. facts.History.Where(h => h.WarehouseId == doc.TargetWarehouseId).Select(h => h.ItemId)]
            : [];
        // APPROVALS-REMOVED (2026-12-10): no adjustment threshold, no second confirmer - the creator submits it.
        const decimal threshold = 0m;

        PlanContext context = new(
            doc.DocType, doc.IsReturn, doc.ReceiptKind, doc.SourceWarehouseId, doc.TargetWarehouseId, twoStep, request.Stage,
            facts.Items, facts.Balances, withHistory, facts.ReturnSources.GetValueOrDefault(doc.Id) ?? [], facts.DispatchRates, threshold, true);
        List<PlanLine> planLines = [.. request.Lines.Select(l => new PlanLine(
            l.Id, l.ItemId, l.Qty, facts.Fractions.GetValueOrDefault(l.UomId, true), l.ConversionFactor, l.StockQty,
            doc.DocType == DocType.StockAdjustment && doc.ExternalRefType != KitchenDocs.MealsInRef ? null : l.Rate, l.SystemQty, l.CountedQty,
            l.ReceivedQty, l.ReturnAgainstLineId, l.SerialNumbers?.Count ?? (int)l.StockQty, l.UnitIds?.Count ?? 0))];
        return StockDocumentPlanner.Plan(context, planLines);
    }

    /// <summary>Which items of these opening balances already moved in the warehouse they open.</summary>
    private static async Task<HashSet<(Guid ItemId, Guid WarehouseId)>> HistoryAsync(InventoryDbContext db, IReadOnlyList<PlanRequest> openings, CancellationToken ct)
    {
        if (openings.Count == 0)
        {
            return [];
        }

        Guid[] itemIds = [.. openings.SelectMany(r => r.Lines).Select(l => l.ItemId).Distinct()];
        Guid[] warehouseIds = [.. openings.Select(r => r.Doc.TargetWarehouseId).OfType<Guid>().Distinct()];
        return [.. (await db.StockLedgerEntries.Where(e => itemIds.Contains(e.ItemId) && warehouseIds.Contains(e.WarehouseId))
            .Select(e => new { e.ItemId, e.WarehouseId }).Distinct().ToListAsync(ct)).Select(e => (e.ItemId, e.WarehouseId))];
    }
#pragma warning restore AMS0002

    /// <summary>Submit (one step) or dispatch (two-step transfer).</summary>
    public static async Task<Result> SubmitAsync(DocumentServices s, StockDocument doc, bool dispatch, CancellationToken ct, bool allowOpeningOverHistory = false)
    {
        InventoryDbContext db = s.Db;
        List<StockDocumentItem> lines = await db.StockDocumentItems.Where(l => l.DocumentId == doc.Id).OrderBy(l => l.LineNo).ToListAsync(ct);

        Result partyCheck = await DocumentRules.CheckPartiesAsync(s, doc.DocType, HeaderOf(doc), atSubmit: true, ct);
        if (partyCheck.IsFailure && !doc.IsReturn)
        {
            return partyCheck;
        }

        // KV2-RV (6): the lendable flag can't change between the plan's read and the post.
        if (lines.Count > 0)
        {
            await LendingStock.AnyLendableAsync(db, [.. lines.Select(l => l.ItemId)], ct);
        }

        if (doc.IsReturn)
        {
            // KV2-RV (1): the original is locked (its cancel holds the same row) and must still be submitted; the return
            // keeps the original's warehouse (4).
            Result original = await CheckReturnOriginalAsync(db, doc, ct);
            if (original.IsFailure)
            {
                return original;
            }
        }

        if (doc.DocType == DocType.PurchaseReceipt && !doc.IsReturn && doc.PurchaseOrderId is { } poId)
        {
            // KV2-RV (3): the PO's remaining quantity is read under its row lock (two receipts serialise).
            await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"PurchaseOrders\" WHERE \"Id\" = {poId} FOR UPDATE").ToListAsync(ct);
            Guid[] named = [.. lines.Where(l => l.PurchaseOrderLineId is not null).Select(l => l.PurchaseOrderLineId!.Value).Distinct()];
            if (named.Length > 0)
            {
                var onOrder = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == poId && named.Contains(l.Id))
                    .Select(l => new { l.Id, l.ProductId }).ToListAsync(ct);
                if (lines.Any(l => l.PurchaseOrderLineId is { } id && !onOrder.Any(o => o.Id == id && o.ProductId == l.ItemId)))
                {
                    return StockErrors.ReceiptLineNotOnOrder;
                }
            }
        }

        if (doc.DocType is DocType.StockAdjustment or DocType.OpeningBalance)
        {
            // The system quantity (adjustment) and the opening history (KV2-RV 3) are read against balances no one can move meanwhile.
            await StockPoster.LockKeysAsync(db, lines.Select(l => (l.ItemId, doc.TargetWarehouseId!.Value)), s.NowUtc, ct);
        }

        if (doc.DocType == DocType.StockIssue && !doc.IsReturn && doc.IssueTo is IssueTo.Family or IssueTo.Sponsor
            && await InventorySettingsReader.GetBoolAsync(db, Domain.SettingKeys.RequireDistributionProof, false, ct)
            && !await db.Attachments.AnyAsync(a => a.OwnerType == AttachmentOwnerType.StockDocument && a.OwnerId == doc.Id && a.Kind == AttachmentKind.Proof && a.IsActive, ct))
        {
            return StockErrors.IssueProofRequired;
        }

        Result<DocumentPlan> plan = await PlanAsync(s, doc, lines, dispatch ? PlanStage.Dispatch : PlanStage.Submit, ct, allowOpeningOverHistory);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        if (doc.DocType == DocType.StockTransfer)
        {
            bool twoStep = await db.Warehouses.AnyAsync(w => w.Id == doc.TargetWarehouseId && w.RequireReceiving, ct);
            if (twoStep != dispatch)
            {
                return twoStep ? StockErrors.TransferNeedsReceive : StockErrors.TransferNeedsTwoStep;
            }
        }

        if (doc.DocType == DocType.PurchaseReceipt && !doc.IsReturn && doc.PurchaseOrderId is not null
            && !s.User.HasPermission(InventoryPermissions.Receipts.OverReceive) && await ExceedsPurchaseOrderAsync(db, doc, lines, ct))
        {
            return StockErrors.ReceiptExceedsPo;
        }

        Result<IReadOnlyList<PostedMove>> posted = await StockPoster.PostAsync(db, VoucherOf(s, doc), ToMoves(plan.Value!.Moves), s.NowUtc, ct);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        foreach (StockDocumentItem line in lines)
        {
            PostedMove? move = posted.Value!.FirstOrDefault(m => m.Move.LineId == line.Id);
            if (move is not null)
            {
                decimal stockQty = Math.Abs(move.Move.Qty);
                line.SetValuation(move.ValuationRate, Math.Abs(move.ValueDifference) > 0 ? Math.Abs(move.ValueDifference) : MovingAverage.Round(stockQty * move.ValuationRate, MovingAverage.ValueScale));
            }
        }

        if (doc.DocType == DocType.StockAdjustment)
        {
            foreach (StockDocumentItem line in lines.Where(l => l.CountedQty is not null))
            {
                line.SetSystemQty(line.SystemQty ?? 0);
            }
        }

        Result lending = await LendingOnSubmitAsync(s, doc, lines, ct);
        if (lending.IsFailure)
        {
            return lending;
        }

        Result status = dispatch ? doc.Dispatch(s.EmployeeId, s.NowUtc) : doc.Submit(s.EmployeeId, s.NowUtc);
        if (status.IsFailure)
        {
            return status;
        }

        await AfterReceiptAsync(s, doc, lines, +1, ct);
        if (!dispatch)
        {
            Submitted(s, doc, lines);
        }

        return Result.Success();
    }

    /// <summary>INV3 P5: the two integration events of a submit, in its own save - <c>StockDocumentSubmitted</c> always, and
    /// <c>GoodsDonationReceived</c> for a Donation receipt (Σ line amounts).</summary>
    private static void Submitted(DocumentServices s, StockDocument doc, IReadOnlyList<StockDocumentItem> lines)
    {
        DateTimeOffset now = s.Time.GetUtcNow();
        s.Db.Outbox().Enqueue(new Contracts.Events.StockDocumentSubmitted(Guid.CreateVersion7(), now, doc.DocType.ToString(), doc.Id, doc.Number));
        if (doc.DocType == DocType.PurchaseReceipt && !doc.IsReturn && doc.ReceiptKind == ReceiptKind.Donation && doc.SupplierId is { } donor)
        {
            s.Db.Outbox().Enqueue(new Contracts.Events.GoodsDonationReceived(
                Guid.CreateVersion7(), now, donor, doc.Id, doc.Number, doc.TargetWarehouseId!.Value, lines.Sum(l => l.Amount ?? 0)));
        }

        // NWF N2 (04, D16): a stock issue that supplies needs completes them - whether the «تنفيذ» press submitted it or a
        // keeper finished the Draft later in Inventory.
        if (NeedIdsOf(doc, lines) is { Count: > 0 } needIds)
        {
            s.Db.Outbox().Enqueue(new Beneficiaries.Contracts.Events.NeedDocumentCompleted(
                Guid.CreateVersion7(), now, needIds, Beneficiaries.Contracts.Needs.NeedDocTypes.StockIssue, doc.Id, doc.Number, doc.PostingDate));
        }
    }

    /// <summary>NWF N2: the needs a (non-return) stock issue supplies, distinct and sorted.</summary>
    private static List<Guid> NeedIdsOf(StockDocument doc, IReadOnlyList<StockDocumentItem> lines) =>
        doc.DocType == DocType.StockIssue && !doc.IsReturn
            ? [.. lines.Where(l => l.NeedId is not null).Select(l => l.NeedId!.Value).Distinct().Order()]
            : [];

    /// <summary>Two-step transfer receive: the target takes the received quantities at the dispatch rate; a shortfall
    /// needs a reason and stays on the line (Sent − Received) - no second document.</summary>
    public static async Task<Result> ReceiveAsync(
        DocumentServices s, StockDocument doc, IReadOnlyList<Contracts.Documents.ReceiveLineInput>? input, string? shortfallReason, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        List<StockDocumentItem> lines = await db.StockDocumentItems.Where(l => l.DocumentId == doc.Id).OrderBy(l => l.LineNo).ToListAsync(ct);
        foreach (StockDocumentItem line in lines)
        {
            decimal received = input?.FirstOrDefault(r => r.LineId == line.Id)?.ReceivedQty ?? line.Qty;
            Result set = line.SetReceived(received);
            if (set.IsFailure)
            {
                return set;
            }
        }

        bool shortfall = lines.Any(l => l.ReceivedQty < l.Qty);
        if (shortfall && string.IsNullOrWhiteSpace(shortfallReason))
        {
            return StockErrors.TransferShortfallReasonRequired;
        }

        Result<DocumentPlan> plan = await PlanAsync(s, doc, lines, PlanStage.Receive, ct);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        // KV2-RV (8): the receive leg is dated the day it is received, not the dispatch date.
        Result<IReadOnlyList<PostedMove>> posted = await StockPoster.PostAsync(db, VoucherOf(s, doc) with { PostingDate = s.Today }, ToMoves(plan.Value!.Moves), s.NowUtc, ct);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        Result done = doc.Receive(s.EmployeeId, s.NowUtc, shortfall ? shortfallReason!.Trim() : null);
        if (done.IsSuccess)
        {
            Submitted(s, doc, lines);
        }

        return done;
    }

    /// <summary>
    /// Cancel: reverse every ledger row of the document with its original rates (availability first), undo its lending
    /// units (Voided, or moved back) and its purchase order progress, publish the receipt cancel. Refused while a submitted
    /// return points at it (<c>Doc.HasReturns</c>).
    /// </summary>
#pragma warning disable AMS0002 // the document's own lines and returns; the cancel handler loaded it through DocumentLoad (write gate)
    public static async Task<Result> CancelAsync(DocumentServices s, StockDocument doc, string reason, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        if (await db.StockDocuments.AnyAsync(r => r.ReturnAgainstId == doc.Id && r.IsActive && r.Status == DocStatus.Submitted, ct))
        {
            return StockErrors.DocHasReturns;
        }

        // KV2-RV (2): a receipt of a closed-short order stays (FIX-1 R1).
        if (doc.DocType == DocType.PurchaseReceipt && !doc.IsReturn && doc.Status == DocStatus.Submitted && doc.PurchaseOrderId is { } poId
            && await db.PurchaseOrders.AnyAsync(p => p.Id == poId && p.Status == PurchaseOrderStatus.ClosedShort, ct))
        {
            return PurchaseOrderErrors.ClosedShortLocked;
        }

        List<StockDocumentItem> lines = await db.StockDocumentItems.Where(l => l.DocumentId == doc.Id).OrderBy(l => l.LineNo).ToListAsync(ct);
        Result units = await LendingOnCancelAsync(s, doc, lines, ct);
        if (units.IsFailure)
        {
            return units;
        }

        StockVoucher reversal = VoucherOf(s, doc) with { PostingDate = s.Today };
        Result<IReadOnlyList<PostedMove>> reversed = await StockPoster.ReverseAsync(db, doc.VoucherType, doc.Id, reversal, s.NowUtc, ct);
        if (reversed.IsFailure)
        {
            return reversed.Error;
        }

        bool wasSubmitted = doc.Status == DocStatus.Submitted;
        Result cancelled = doc.Cancel(reason, s.EmployeeId, s.NowUtc);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        if (wasSubmitted)
        {
            await AfterReceiptAsync(s, doc, lines, -1, ct);

            // NWF N2 (04): cancelling a submitted need-linked issue reverses its needs (dated today, like the reversal).
            if (NeedIdsOf(doc, lines) is { Count: > 0 } needIds)
            {
                db.Outbox().Enqueue(new Beneficiaries.Contracts.Events.NeedDocumentReversed(
                    Guid.CreateVersion7(), s.Time.GetUtcNow(), needIds, Beneficiaries.Contracts.Needs.NeedDocTypes.StockIssue, doc.Id, doc.Number,
                    ReversalNumber: null, s.Today, reason));
            }
        }

        return Result.Success();
    }
#pragma warning restore AMS0002

    public static StockDocument.Header HeaderOf(StockDocument d) => new(
        d.PostingDate, d.SourceWarehouseId, d.TargetWarehouseId, d.ReceiptKind, d.SupplierId, d.IssueTo, d.FamilyId, d.BeneficiaryId,
        d.PurchaseOrderId, d.Reason, d.ReferenceNumber, d.Notes);

    private static StockVoucher VoucherOf(DocumentServices s, StockDocument doc) =>
        new(doc.VoucherType, doc.Id, doc.Number, doc.PostingDate, s.EmployeeId);

    private static List<StockMove> ToMoves(IReadOnlyList<PlannedMove> moves) =>
        [.. moves.Select(m => new StockMove(m.ItemId, m.WarehouseId, m.Qty, m.Rate, m.LineId, m.TakesOutRate))];

#pragma warning disable AMS0002 // the return's original document; the caller passed the return's write gate
    private static async Task<Result> CheckReturnOriginalAsync(InventoryDbContext db, StockDocument doc, CancellationToken ct)
    {
        Guid originalId = doc.ReturnAgainstId!.Value;
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"StockDocuments\" WHERE \"Id\" = {originalId} FOR UPDATE").ToListAsync(ct);
        var original = await db.StockDocuments.AsNoTracking().Where(d => d.Id == originalId)
            .Select(d => new { d.Status, d.IsActive, d.SourceWarehouseId, d.TargetWarehouseId }).FirstOrDefaultAsync(ct);
        if (original is null || !original.IsActive || original.Status != DocStatus.Submitted)
        {
            return StockErrors.ReturnOriginalNotSubmitted;
        }

        bool sameWarehouse = doc.DocType == DocType.PurchaseReceipt
            ? doc.SourceWarehouseId == original.TargetWarehouseId
            : doc.TargetWarehouseId == original.SourceWarehouseId;
        return sameWarehouse ? Result.Success() : StockErrors.ReturnWarehouseMismatch;
    }

    /// <summary>What the submitted returns took back from each of these lines (stock unit); a line nothing came back of has no entry.</summary>
    public static async Task<Dictionary<Guid, decimal>> ReturnedAsync(InventoryDbContext db, Guid[] lineIds, CancellationToken ct) =>
        await db.StockDocumentItems.AsNoTracking()
            .Where(l => l.ReturnAgainstLineId != null && lineIds.Contains(l.ReturnAgainstLineId.Value)
                && db.StockDocuments.Any(d => d.Id == l.DocumentId && d.IsActive && d.Status == DocStatus.Submitted))
            .GroupBy(l => l.ReturnAgainstLineId!.Value).Select(g => new { g.Key, Qty = g.Sum(l => l.StockQty) })
            .ToDictionaryAsync(g => g.Key, g => g.Qty, ct);

    /// <summary>Per return, the lines of its original and what other submitted returns already took back from each.</summary>
    private static async Task<IReadOnlyDictionary<Guid, Dictionary<Guid, ReturnSource>>> ReturnSourcesAsync(
        InventoryDbContext db, IReadOnlyList<StockDocument> returns, CancellationToken ct)
    {
        if (returns.Count == 0)
        {
            return new Dictionary<Guid, Dictionary<Guid, ReturnSource>>();
        }

        Guid[] originals = [.. returns.Select(r => r.ReturnAgainstId).OfType<Guid>().Distinct()];
        var original = await db.StockDocumentItems.AsNoTracking().Where(l => originals.Contains(l.DocumentId))
            .Select(l => new { l.Id, l.DocumentId, l.ItemId, l.StockQty, l.ValuationRate }).ToListAsync(ct);
        Guid[] ids = [.. original.Select(o => o.Id)];
        var returned = (await db.StockDocumentItems.AsNoTracking()
            .Where(l => l.ReturnAgainstLineId != null && ids.Contains(l.ReturnAgainstLineId.Value)
                && db.StockDocuments.Any(d => d.Id == l.DocumentId && d.IsActive && d.Status == DocStatus.Submitted))
            .Select(l => new { LineId = l.ReturnAgainstLineId!.Value, l.DocumentId, l.StockQty }).ToListAsync(ct)).ToLookup(r => r.LineId);
        return returns.ToDictionary(r => r.Id, r => original.Where(o => o.DocumentId == r.ReturnAgainstId).ToDictionary(o => o.Id, o => new ReturnSource(
            o.Id, o.ItemId, o.StockQty, o.ValuationRate ?? 0, returned[o.Id].Where(x => x.DocumentId != r.Id).Sum(x => x.StockQty))));
    }
#pragma warning restore AMS0002

    private static async Task<bool> ExceedsPurchaseOrderAsync(InventoryDbContext db, StockDocument doc, List<StockDocumentItem> lines, CancellationToken ct)
    {
        var poLines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == doc.PurchaseOrderId)
            .OrderBy(l => l.CreatedAtUtc).Select(l => new { l.Id, l.ProductId, l.Quantity, l.ReceivedQuantity, l.ConversionFactor }).ToListAsync(ct);
        foreach (IGrouping<Guid?, StockDocumentItem> group in lines.GroupBy(l => l.PurchaseOrderLineId ?? poLines.FirstOrDefault(p => p.ProductId == l.ItemId)?.Id))
        {
            var po = poLines.FirstOrDefault(p => p.Id == group.Key);
            if (po is null)
            {
                continue;
            }

            decimal inPoUnit = group.Sum(l => l.StockQty) / po.ConversionFactor;
            if (inPoUnit > po.Quantity - po.ReceivedQuantity)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A PR's purchase order, its vendor event (C2) and the PO event (C3). <paramref name="sign"/> −1 on cancel.</summary>
    private static async Task AfterReceiptAsync(DocumentServices s, StockDocument doc, List<StockDocumentItem> lines, int sign, CancellationToken ct)
    {
        if (doc.DocType != DocType.PurchaseReceipt)
        {
            return;
        }

        InventoryDbContext db = s.Db;
        if (doc.IsReturn)
        {
            if (doc.SupplierId is null)
            {
                return;
            }

            // PO-6S G1: a vendor purchase return becomes a Draft Finance income (money back from the supplier).
            if (sign > 0)
            {
                await VendorReceiptEvents.ReturnConfirmedAsync(
                    db, s.Suppliers, doc.Id, doc.Number, doc.PostingDate, doc.SupplierId!.Value, doc.SourceWarehouseId!.Value,
                    doc.PurchaseOrderId, doc.ReturnAgainstId, [.. lines.Select(l => l.Amount)], s.Time.GetUtcNow(), ct);
            }
            else
            {
                await VendorReceiptEvents.ReturnCancelledAsync(db, s.Suppliers, doc.Id, doc.Number, doc.SupplierId!.Value, doc.CancelReason, s.Time.GetUtcNow(), ct);
            }

            return;
        }

        if (await PurchaseOrderReceiving.ApplyAsync(db, doc.PurchaseOrderId, lines.Select(l => (l.PurchaseOrderLineId, l.ItemId, l.StockQty)), sign, ct) is { } order)
        {
            await PurchaseOrderReceiving.PublishReceivedAsync(db, order, s.Time.GetUtcNow(), ct);
        }

        if (sign > 0)
        {
            await VendorReceiptEvents.ConfirmedAsync(
                db, s.Suppliers, doc.Id, doc.Number, doc.PostingDate, doc.SupplierId!.Value, doc.TargetWarehouseId!.Value, doc.PurchaseOrderId,
                [.. lines.Select(l => (l.StockQty, l.ValuationRate))], s.Time.GetUtcNow(), ct);

            // KPW (owner decision 2): «تحديث سعر الصنف؟» - the ticked lines' price becomes the supplier's last known price.
            List<SupplierPriceLine> prices = [.. lines.Where(l => l.UpdateSupplierPrice && l.ValuationRate is > 0)
                .Select(l => new SupplierPriceLine(l.ItemId, l.ValuationRate!.Value))];
            if (prices.Count > 0)
            {
                db.Outbox().Enqueue(new SupplierPricesReceived(Guid.CreateVersion7(), s.Time.GetUtcNow(), doc.SupplierId!.Value, doc.Id, doc.Number, prices));
            }
        }
        else
        {
            await VendorReceiptEvents.CancelledAsync(db, s.Suppliers, doc.Id, doc.Number, doc.SupplierId!.Value, doc.CancelReason, s.Time.GetUtcNow(), ct);
        }
    }

    /// <summary>D17: PR / OB lending lines create one Available unit per stock unit (serial or auto-number); ST lending lines
    /// move their picked units (Available in the source) to the target.</summary>
#pragma warning disable AMS0002 // the document's own units; the caller passed the document's warehouse write gate (DocumentLoad)
    private static async Task<Result> LendingOnSubmitAsync(DocumentServices s, StockDocument doc, List<StockDocumentItem> lines, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        Guid[] itemIds = [.. lines.Select(l => l.ItemId).Distinct()];
        HashSet<Guid> lendable = [.. await db.Items.Where(i => itemIds.Contains(i.Id) && i.IsLendable).Select(i => i.Id).ToListAsync(ct)];
        if (lendable.Count == 0 || doc.IsReturn)
        {
            return Result.Success();
        }

        foreach (StockDocumentItem line in lines.Where(l => lendable.Contains(l.ItemId)))
        {
            if (doc.DocType is DocType.PurchaseReceipt or DocType.OpeningBalance)
            {
                int count = (int)line.StockQty;
                for (int i = 0; i < count; i++)
                {
                    string number = await LendableUnitWriter.NextUnitNumberAsync(db, ct);
                    Result<LendableUnit> unit = LendableUnit.Create(
                        number, line.ItemId, doc.SupplierId, doc.TargetWarehouseId!.Value, line.SerialNumbers?.ElementAtOrDefault(i),
                        doc.DocType == DocType.OpeningBalance ? UnitCondition.Good : UnitCondition.New, doc.PostingDate, line.ValuationRate,
                        line.Id, null);
                    if (unit.IsFailure)
                    {
                        return unit.Error;
                    }

                    Result<LendableUnit> created = await LendableUnitWriter.CreateAsync(db, unit.Value!, new UnitEventContext(
                        doc.DocType == DocType.OpeningBalance ? UnitEventType.Registered : UnitEventType.Received, s.NowUtc, s.EmployeeId,
                        DocumentType: doc.DocType.ToString(), DocumentId: doc.Id, DocumentNumber: doc.Number), ct);
                    if (created.IsFailure)
                    {
                        return created.Error;
                    }
                }
            }
            else if (doc.DocType == DocType.StockTransfer)
            {
                foreach (Guid unitId in line.UnitIds ?? [])
                {
                    bool fits = await db.LendableUnits.AnyAsync(u => u.Id == unitId && u.ProductId == line.ItemId && u.WarehouseId == doc.SourceWarehouseId
                        && u.Status == LendableUnitStatus.Available, ct);
                    if (!fits)
                    {
                        return StockErrors.TransferUnitsRequired;
                    }

                    Result<UnitSnapshot> moved = await LendableUnitWriter.ChangeAsync(
                        db, unitId, LendableUnitStatus.Available, new UnitChange(LendableUnitStatus.Available, SetWarehouse: true, WarehouseId: doc.TargetWarehouseId),
                        new UnitEventContext(UnitEventType.Moved, s.NowUtc, s.EmployeeId, DocumentType: doc.DocType.ToString(), DocumentId: doc.Id, DocumentNumber: doc.Number), ct);
                    if (moved.IsFailure)
                    {
                        return moved.Error;
                    }
                }
            }
        }

        return Result.Success();
    }
#pragma warning restore AMS0002

    /// <summary>Cancelling a PR / OB that created units: every unit must still be Available, in its warehouse, never lent -
    /// they become Voided (R4); otherwise <c>Receipt.UnitsInUse</c>. A one-step ST moves its units back.</summary>
#pragma warning disable AMS0002 // the document's own units; the caller passed the document's warehouse write gate (DocumentLoad)
    private static async Task<Result> LendingOnCancelAsync(DocumentServices s, StockDocument doc, List<StockDocumentItem> lines, CancellationToken ct)
    {
        InventoryDbContext db = s.Db;
        UnitEventContext context = new(UnitEventType.Voided, s.NowUtc, s.EmployeeId, DocumentType: doc.DocType.ToString(), DocumentId: doc.Id, DocumentNumber: doc.Number);
        if (doc.DocType is DocType.PurchaseReceipt or DocType.OpeningBalance && !doc.IsReturn)
        {
            Guid[] lineIds = [.. lines.Select(l => l.Id)];
            var units = await db.LendableUnits.AsNoTracking().Where(u => u.SourceDocumentItemId != null && lineIds.Contains(u.SourceDocumentItemId.Value))
                .Select(u => new { u.Id, u.Status, u.TimesLent, u.WarehouseId }).ToListAsync(ct);
            if (units.Any(u => u.Status != LendableUnitStatus.Available || u.TimesLent > 0 || u.WarehouseId != doc.TargetWarehouseId))
            {
                return StockErrors.ReceiptUnitsInUse;
            }

            foreach (var unit in units)
            {
                Result<UnitSnapshot> voided = await LendableUnitWriter.ChangeAsync(db, unit.Id, LendableUnitStatus.Available, new UnitChange(LendableUnitStatus.Voided), context, ct);
                if (voided.IsFailure)
                {
                    return voided.Error;
                }
            }
        }
        else if (doc.DocType == DocType.StockTransfer && doc.Status == DocStatus.Submitted)
        {
            foreach (Guid unitId in lines.SelectMany(l => l.UnitIds ?? []))
            {
                if (!await db.LendableUnits.AnyAsync(u => u.Id == unitId && u.Status == LendableUnitStatus.Available && u.WarehouseId == doc.TargetWarehouseId, ct))
                {
                    return StockErrors.ReceiptUnitsInUse;
                }

                Result<UnitSnapshot> moved = await LendableUnitWriter.ChangeAsync(
                    db, unitId, LendableUnitStatus.Available, new UnitChange(LendableUnitStatus.Available, SetWarehouse: true, WarehouseId: doc.SourceWarehouseId),
                    context with { Type = UnitEventType.Moved }, ct);
                if (moved.IsFailure)
                {
                    return moved.Error;
                }
            }
        }

        return Result.Success();
    }
#pragma warning restore AMS0002
}
