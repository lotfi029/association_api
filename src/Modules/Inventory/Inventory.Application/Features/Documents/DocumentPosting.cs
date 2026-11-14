using BuildingBlocks.Outbox;
using Inventory.Application.Features.Purchasing;
using Inventory.Contracts;
using Inventory.Domain.Attachments;
using Inventory.Domain.Documents;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Lendings;
using Inventory.Infrastructure.Settings;
using Inventory.Infrastructure.Stock;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Documents;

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
        bool allowOpeningOverHistory = false)
    {
        InventoryDbContext db = s.Db;
        Guid[] itemIds = [.. lines.Select(l => l.ItemId).Distinct()];
        Dictionary<Guid, PlanItem> items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Join(db.UnitsOfMeasure, i => i.StockUomId, u => u.Id, (i, u) => new PlanItem(i.Id, i.IsTemplate, i.IsLendable, i.IsActive, u.AllowsFractions))
            .ToDictionaryAsync(i => i.ItemId, ct);
        Guid[] uomIds = [.. lines.Select(l => l.UomId).Distinct()];
        Dictionary<Guid, bool> fractions = await db.UnitsOfMeasure.AsNoTracking().Where(u => uomIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.AllowsFractions, ct);

        // INV3-W AF-6: the lending register (a thin OB) adds devices to an item that already has units in the warehouse.
        HashSet<Guid> history = doc.DocType == DocType.OpeningBalance && !allowOpeningOverHistory
            ? [.. await db.StockLedgerEntries.Where(e => itemIds.Contains(e.ItemId) && e.WarehouseId == doc.TargetWarehouseId).Select(e => e.ItemId).Distinct().ToListAsync(ct)]
            : [];

        Dictionary<Guid, ReturnSource> returnSources = doc.IsReturn ? await ReturnSourcesAsync(db, doc, ct) : [];

        Dictionary<Guid, decimal> dispatchRates = stage == PlanStage.Receive
            ? (await db.StockLedgerEntries.Where(e => e.VoucherType == VoucherType.StockTransfer && e.VoucherId == doc.Id && e.ActualQty < 0 && !e.IsReversal && e.VoucherLineId != null)
                    .Select(e => new { LineId = e.VoucherLineId!.Value, e.ActualQty, e.StockValueDifference }).ToListAsync(ct))
                .ToDictionary(e => e.LineId, e => MovingAverage.Round(e.StockValueDifference / e.ActualQty, MovingAverage.RateScale))
            : [];

        Dictionary<(Guid, Guid), MovingAverage.State> balances = doc.DocType == DocType.StockAdjustment
            ? await StockPoster.ReadAsync(db, itemIds.Select(i => (i, doc.TargetWarehouseId!.Value)), ct)
            : [];

        bool twoStep = doc.DocType == DocType.StockTransfer
            && await db.Warehouses.AnyAsync(w => w.Id == doc.TargetWarehouseId && w.RequireReceiving, ct);
        decimal threshold = doc.DocType == DocType.StockAdjustment
            ? await InventorySettingsReader.GetDecimalAsync(db, Domain.SettingKeys.AdjustmentApprovalThreshold, 0m, ct)
            : 0m;

        PlanContext context = new(
            doc.DocType, doc.IsReturn, doc.ReceiptKind, doc.SourceWarehouseId, doc.TargetWarehouseId, twoStep, stage,
            items, balances, history, returnSources, dispatchRates, threshold, s.User.HasPermission(InventoryPermissions.Adjustments.Approve));
        List<PlanLine> planLines = [.. lines.Select(l => new PlanLine(
            l.Id, l.ItemId, l.Qty, fractions.GetValueOrDefault(l.UomId, true), l.ConversionFactor, l.StockQty, l.Rate, l.SystemQty, l.CountedQty,
            l.ReceivedQty, l.ReturnAgainstLineId, l.SerialNumbers?.Count ?? (int)l.StockQty, l.UnitIds?.Count ?? 0))];
        return StockDocumentPlanner.Plan(context, planLines);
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

        if (doc.DocType == DocType.StockAdjustment)
        {
            // The system quantity is checked against a balance no one can move meanwhile.
            await StockPoster.LockKeysAsync(db, lines.Select(l => (l.ItemId, doc.TargetWarehouseId!.Value)), s.NowUtc, ct);
        }

        if (doc.DocType == DocType.StockIssue && !doc.IsReturn && doc.IssueTo == IssueTo.Family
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
    }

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

        Result<IReadOnlyList<PostedMove>> posted = await StockPoster.PostAsync(db, VoucherOf(s, doc), ToMoves(plan.Value!.Moves), s.NowUtc, ct);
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

#pragma warning disable AMS0002 // the return's original document lines; the caller passed the return's write gate
    private static async Task<Dictionary<Guid, ReturnSource>> ReturnSourcesAsync(InventoryDbContext db, StockDocument doc, CancellationToken ct)
    {
        var original = await db.StockDocumentItems.AsNoTracking().Where(l => l.DocumentId == doc.ReturnAgainstId)
            .Select(l => new { l.Id, l.ItemId, l.StockQty, l.ValuationRate }).ToListAsync(ct);
        Guid[] ids = [.. original.Select(o => o.Id)];
        var returned = await db.StockDocumentItems.AsNoTracking()
            .Where(l => l.ReturnAgainstLineId != null && ids.Contains(l.ReturnAgainstLineId.Value)
                && db.StockDocuments.Any(d => d.Id == l.DocumentId && d.Id != doc.Id && d.IsActive && d.Status == DocStatus.Submitted))
            .GroupBy(l => l.ReturnAgainstLineId!.Value).Select(g => new { g.Key, Qty = g.Sum(l => l.StockQty) }).ToListAsync(ct);
        return original.ToDictionary(o => o.Id, o => new ReturnSource(
            o.Id, o.ItemId, o.StockQty, o.ValuationRate ?? 0, returned.FirstOrDefault(r => r.Key == o.Id)?.Qty ?? 0));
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
        if (doc.DocType != DocType.PurchaseReceipt || doc.IsReturn)
        {
            return;
        }

        InventoryDbContext db = s.Db;
        if (await PurchaseOrderReceiving.ApplyAsync(db, doc.PurchaseOrderId, lines.Select(l => (l.PurchaseOrderLineId, l.ItemId, l.StockQty)), sign, ct) is { } order)
        {
            await PurchaseOrderReceiving.PublishReceivedAsync(db, order, s.Time.GetUtcNow(), ct);
        }

        if (sign > 0)
        {
            await VendorReceiptEvents.ConfirmedAsync(
                db, s.Suppliers, doc.Id, doc.Number, doc.PostingDate, doc.SupplierId!.Value, doc.TargetWarehouseId!.Value, doc.PurchaseOrderId,
                doc.SeasonId, [.. lines.Select(l => (l.StockQty, l.ValuationRate))], s.Time.GetUtcNow(), ct);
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
