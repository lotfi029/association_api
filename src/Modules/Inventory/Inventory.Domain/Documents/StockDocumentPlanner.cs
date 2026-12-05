using Inventory.Domain.Errors;
using Inventory.Domain.Items;
using Inventory.Domain.Stock;
using SharedKernel;

namespace Inventory.Domain.Documents;

/// <summary>What the planner needs to know about an item.</summary>
internal sealed record PlanItem(Guid ItemId, bool IsTemplate, bool IsLendable, bool IsActive, bool StockUnitAllowsFractions);

/// <summary>One document line as the planner sees it (quantities as stored on the line).</summary>
internal sealed record PlanLine(
    Guid LineId, Guid ItemId, decimal Qty, bool LineUnitAllowsFractions, decimal Factor, decimal StockQty, decimal? Rate,
    decimal? SystemQty, decimal? CountedQty, decimal? ReceivedQty, Guid? ReturnAgainstLineId, int SerialCount, int UnitCount);

/// <summary>A line of the original document a return points at: its item, its stock qty, the rate it moved at (per stock
/// unit) and what submitted returns already took back.</summary>
internal sealed record ReturnSource(Guid LineId, Guid ItemId, decimal StockQty, decimal Rate, decimal AlreadyReturned);

internal enum PlanStage
{
    Submit = 1,
    Dispatch = 2,
    Receive = 3,
}

internal sealed record PlanContext(
    DocType Type, bool IsReturn, ReceiptKind? Kind, Guid? Source, Guid? Target, bool TwoStep, PlanStage Stage,
    IReadOnlyDictionary<Guid, PlanItem> Items,
    IReadOnlyDictionary<(Guid ItemId, Guid WarehouseId), MovingAverage.State> Balances,
    IReadOnlySet<Guid> ItemsWithHistory,
    IReadOnlyDictionary<Guid, ReturnSource> ReturnSources,
    IReadOnlyDictionary<Guid, decimal> DispatchRates,
    decimal ApprovalThreshold,
    bool CanApprove);

/// <summary>One planned move: +in / −out in stock units; <see cref="Rate"/> as for the poster's move;
/// <see cref="TakesOutRate"/>: an in-move valued at the rate its line's out-move left at (ST one-step).</summary>
internal sealed record PlannedMove(Guid ItemId, Guid WarehouseId, decimal Qty, decimal? Rate, Guid LineId, bool TakesOutRate);

/// <summary>The moves, the SA differences per line (stock unit) and the SA value checked against the threshold.</summary>
internal sealed record DocumentPlan(IReadOnlyList<PlannedMove> Moves, IReadOnlyDictionary<Guid, decimal> Differences, decimal AdjustmentValue);

/// <summary>
/// INV3 (plan §5, WORKFLOWS §6-§10), pure - no DbContext, no clock. Turns a document into stock moves, or the first rule
/// it breaks. Used by submit / dispatch / receive and by the preview (the prototype's "effect on stock" panel).
/// <list type="bullet">
/// <item>Every type: at least one line (ITEM-ATTR: an item with attributes is stocked like any other); an active item (not checked on a return);
/// whole numbers where the line unit or the stock unit takes no fractions (<c>Uom.FractionNotAllowed</c>).</item>
/// <item>OB: one line per item (<c>Doc.DuplicateItem</c>); no ledger history in the warehouse
/// (<c>OpeningBalance.ItemHasHistory</c>); a rate on every line; +stock qty at rate ÷ factor.</item>
/// <item>PR: a rate on every line; a donation line's rate &gt; 0 (D13); +stock qty at rate ÷ factor. A PR return: −qty at
/// the original line's rate, at most what is left on it (<c>Return.ExceedsOriginal</c>).</item>
/// <item>SI: −qty at the current rate. An SI return: +qty at the original issue rate, at most what is left.</item>
/// <item>ST: one step: −qty at the source, +qty at the target at the rate it left at. Two step: dispatch takes it out of
/// the source, receive puts the received qty into the target at the dispatch rate.</item>
/// <item>SA: one line per item; lines with no counted qty are dropped; the system qty must equal the balance now
/// (<c>Adjustment.StockChanged</c>); ±(counted − system) at the current rate (or the last one at zero); a total value
/// above the threshold needs <c>Adjustments.Approve</c> (0 = off).</item>
/// <item>Lending items (D17): SI, SA and PR returns refuse them; PR / OB need one serial per stock unit; ST needs one
/// picked unit per stock unit and moves only one step.</item>
/// </list>
/// </summary>
internal static class StockDocumentPlanner
{
    public static Result<DocumentPlan> Plan(PlanContext ctx, IReadOnlyList<PlanLine> allLines)
    {
        IReadOnlyList<PlanLine> lines = ctx.Type == DocType.StockAdjustment ? [.. allLines.Where(l => l.CountedQty is not null)] : allLines;
        if (allLines.Count == 0)
        {
            return StockErrors.DocNoLines;
        }

        if (lines.Count == 0)
        {
            return StockErrors.AdjustmentCountedRequired;
        }

        if (ctx.Type is DocType.OpeningBalance or DocType.StockAdjustment && lines.GroupBy(l => l.ItemId).Any(g => g.Count() > 1))
        {
            return StockErrors.DocDuplicateItem;
        }

        foreach (PlanLine line in lines)
        {
            if (!ctx.Items.TryGetValue(line.ItemId, out PlanItem? item))
            {
                return ProductErrors.NotFound;
            }

            if (!item.IsActive && !ctx.IsReturn)
            {
                return StockErrors.ItemInactive;
            }

            decimal qty = ctx.Type == DocType.StockAdjustment ? line.CountedQty!.Value : line.Qty;
            if (!line.LineUnitAllowsFractions && !UomResolver.IsWhole(qty) || !item.StockUnitAllowsFractions && !UomResolver.IsWhole(line.StockQty))
            {
                return ItemErrors.FractionNotAllowed;
            }

            if (ctx.Type != DocType.StockAdjustment && line.Qty <= 0)
            {
                return DomainErrors.ValueOutOfRange;
            }

            if (item.IsLendable && LendingRule(ctx, line) is { } lendingError)
            {
                return lendingError;
            }
        }

        List<PlannedMove> moves = [];
        Dictionary<Guid, decimal> differences = [];
        decimal adjustmentValue = 0;
        foreach (PlanLine line in lines)
        {
            switch (ctx.Type)
            {
                case DocType.OpeningBalance:
                    if (ctx.ItemsWithHistory.Contains(line.ItemId))
                    {
                        return StockErrors.OpeningBalanceItemHasHistory;
                    }

                    if (line.Rate is null)
                    {
                        return StockErrors.ReceiptRateRequired;
                    }

                    moves.Add(new PlannedMove(line.ItemId, ctx.Target!.Value, line.StockQty, StockRate(line.Rate.Value, line.Factor), line.LineId, false));
                    break;

                case DocType.PurchaseReceipt when !ctx.IsReturn:
                    // KPW: a purchase line needs its real unit price (> 0) - it values the stock and the Finance expense.
                    if (line.Rate is null || ctx.Kind != ReceiptKind.Donation && line.Rate <= 0)
                    {
                        return StockErrors.ReceiptRateRequired;
                    }

                    if (ctx.Kind == ReceiptKind.Donation && line.Rate <= 0)
                    {
                        return StockErrors.ReceiptDonationRateRequired;
                    }

                    moves.Add(new PlannedMove(line.ItemId, ctx.Target!.Value, line.StockQty, StockRate(line.Rate.Value, line.Factor), line.LineId, false));
                    break;

                case DocType.PurchaseReceipt or DocType.StockIssue when ctx.IsReturn:
                    {
                        if (line.ReturnAgainstLineId is not { } againstId || !ctx.ReturnSources.TryGetValue(againstId, out ReturnSource? source)
                            || source.ItemId != line.ItemId)
                        {
                            return StockErrors.ReturnLineNotOnOriginal;
                        }

                        decimal returnedHere = lines.Where(l => l.ReturnAgainstLineId == againstId).Sum(l => l.StockQty);
                        if (returnedHere > source.StockQty - source.AlreadyReturned)
                        {
                            return StockErrors.ReturnExceedsOriginal;
                        }

                        bool outOfStock = ctx.Type == DocType.PurchaseReceipt;
                        moves.Add(new PlannedMove(
                            line.ItemId, outOfStock ? ctx.Source!.Value : ctx.Target!.Value, outOfStock ? -line.StockQty : line.StockQty,
                            source.Rate, line.LineId, false));
                        break;
                    }

                case DocType.StockIssue:
                    moves.Add(new PlannedMove(line.ItemId, ctx.Source!.Value, -line.StockQty, null, line.LineId, false));
                    break;

                case DocType.StockTransfer when ctx.Stage == PlanStage.Receive:
                    {
                        decimal received = MovingAverage.Round((line.ReceivedQty ?? line.Qty) * line.Factor, MovingAverage.QtyScale);
                        if (received > 0)
                        {
                            moves.Add(new PlannedMove(line.ItemId, ctx.Target!.Value, received, ctx.DispatchRates.GetValueOrDefault(line.LineId), line.LineId, false));
                        }

                        break;
                    }

                case DocType.StockTransfer:
                    moves.Add(new PlannedMove(line.ItemId, ctx.Source!.Value, -line.StockQty, null, line.LineId, false));
                    if (ctx.Stage == PlanStage.Submit)
                    {
                        moves.Add(new PlannedMove(line.ItemId, ctx.Target!.Value, line.StockQty, null, line.LineId, true));
                    }

                    break;

                case DocType.StockAdjustment:
                    {
                        MovingAverage.State balance = ctx.Balances.GetValueOrDefault((line.ItemId, ctx.Target!.Value));
                        if (line.SystemQty != balance.Qty)
                        {
                            return StockErrors.AdjustmentStockChanged;
                        }

                        decimal diff = line.CountedQty!.Value - balance.Qty;
                        if (diff == 0)
                        {
                            break;
                        }

                        differences[line.LineId] = diff;
                        adjustmentValue += MovingAverage.Round(Math.Abs(diff) * balance.Rate, MovingAverage.ValueScale);
                        // A meals-in SA (and only it - DocumentPosting passes no rate for any other SA) values its increase at its own rate.
                        decimal? inRate = diff > 0 && line.Rate is { } r ? StockRate(r, line.Factor) : null;
                        moves.Add(new PlannedMove(line.ItemId, ctx.Target!.Value, diff, inRate, line.LineId, false));
                        break;
                    }
            }
        }

        if (ctx.Type == DocType.StockAdjustment && ctx.ApprovalThreshold > 0 && adjustmentValue > ctx.ApprovalThreshold && !ctx.CanApprove)
        {
            return StockErrors.AdjustmentNeedsApproval;
        }

        return new DocumentPlan(moves, differences, adjustmentValue);
    }

    /// <summary>A line rate is per line unit; the ledger rate is per stock unit.</summary>
    public static decimal StockRate(decimal lineRate, decimal factor) => MovingAverage.Round(lineRate / factor, MovingAverage.RateScale);

    private static Error? LendingRule(PlanContext ctx, PlanLine line) => ctx.Type switch
    {
        DocType.StockIssue => StockErrors.IssueItemIsLendable,
        DocType.StockAdjustment => StockErrors.AdjustmentItemIsLendable,
        DocType.PurchaseReceipt when ctx.IsReturn => StockErrors.ReturnItemIsLendable,
        DocType.PurchaseReceipt or DocType.OpeningBalance when line.SerialCount != line.StockQty => StockErrors.ReceiptSerialCountMismatch,
        DocType.StockTransfer when ctx.TwoStep => StockErrors.TransferLendingOneStepOnly,
        DocType.StockTransfer when line.UnitCount != line.StockQty => StockErrors.TransferUnitsRequired,
        _ => null,
    };
}
