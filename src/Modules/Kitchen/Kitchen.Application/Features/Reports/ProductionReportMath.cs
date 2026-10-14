using Inventory.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;

namespace Kitchen.Application.Features.Reports;

/// <summary>
/// FIX-3 (C10, rev R15): R1's cost (§4) and money (§5) arithmetic, in ONE place - the single-order builder
/// (<see cref="ProductionReportBuilder"/>) and the set-based plan report both call it, so a plan row always equals its
/// order's own report. Pure: the callers load the data (one order, or every order of a plan at once).
/// <list type="bullet">
/// <item><b>Cost:</b> valued = Σ qty × batch unit value; unvalued priced by the estimate frozen at produce (FIX-2 B3) for a
/// produced order with <c>UnpricedCount</c>, else the live E4 estimate; the totals of a produced order are its F7
/// snapshot.</item>
/// <item><b>Money:</b> the order's share of each PO line (FIX-2 B2; the whole line with no share rows): budgeted = share ×
/// estimate, actual = valued received (share) × actual unit value, variance = valued received (share) × (actual −
/// estimate) (FIX-2 B1); still needed = the unreceived share × estimate while the PO is open.</item>
/// </list>
/// </summary>
internal static class ProductionReportMath
{
    public static ProductionReportCost Cost(
        ProductionOrder order, IReadOnlyCollection<Guid> productIds, IReadOnlyList<ProductionConsumption> consumption,
        IReadOnlyDictionary<Guid, UnitCostEstimate> liveEstimates, decimal? producedQty, Func<Guid, string> name)
    {
        bool frozen = order.Status == ProductionOrderStatus.Produced && order.UnpricedCount is not null;
        // KX (C4/X-D19): an overhead extra's consumption is outside the meal - left out of every line and total here, and
        // reported only as ExtrasOverheadCost.
        consumption = [.. consumption.Where(c => !c.ChargeToOverhead)];
        List<ProductionReportCostLine> lines = [.. productIds.Select(p =>
        {
            List<ProductionConsumption> used = [.. consumption.Where(c => c.ProductId == p)];
            decimal valuedQty = used.Where(c => c.UnitValue is not null).Sum(c => c.Quantity);
            decimal valuedCost = used.Where(c => c.UnitValue is not null).Sum(c => c.Quantity * c.UnitValue!.Value);
            List<ProductionConsumption> unvalued = [.. used.Where(c => c.UnitValue is null)];
            decimal unvaluedQty = unvalued.Sum(c => c.Quantity);
            if (frozen)
            {
                decimal frozenValue = unvalued.Sum(c => c.Quantity * (c.EstimatedUnitValue ?? 0));
                bool priced = unvalued.Count > 0 && unvalued.All(c => c.EstimatedUnitValue is not null);
                string source = unvalued.FirstOrDefault()?.EstimateSource switch
                {
                    ConsumptionEstimateSource.Catalogue => UnitCostSources.Catalogue,
                    ConsumptionEstimateSource.LastReceipt => UnitCostSources.LastReceipt,
                    _ => UnitCostSources.None,
                };
                return new ProductionReportCostLine(
                    p, name(p), valuedQty, valuedCost, unvaluedQty, priced && unvaluedQty > 0 ? Math.Round(frozenValue / unvaluedQty, 4) : null,
                    source, frozenValue, IsFrozen: true);
            }

            UnitCostEstimate? estimate = liveEstimates.GetValueOrDefault(p);
            return new ProductionReportCostLine(
                p, name(p), valuedQty, valuedCost, unvaluedQty, estimate?.UnitCost, estimate?.Source ?? UnitCostSources.None,
                unvaluedQty * (estimate?.UnitCost ?? 0));
        }).OrderBy(c => c.ProductNameAr, StringComparer.Ordinal)];

        decimal valuedTotal = lines.Sum(c => c.ValuedCost ?? 0);
        bool snapshot = order.Status == ProductionOrderStatus.Produced && order.EstimatedUnvaluedValue is not null;
        decimal estimatedUnvalued = snapshot ? order.EstimatedUnvaluedValue!.Value : lines.Sum(c => c.EstimatedValue ?? 0);
        decimal full = snapshot ? order.EstimatedFullCost!.Value : valuedTotal + estimatedUnvalued;
        return new ProductionReportCost(
            lines, valuedTotal, lines.Sum(c => c.UnvaluedQty), estimatedUnvalued, full,
            producedQty is > 0 ? Math.Round(valuedTotal / producedQty.Value, 4) : null,
            producedQty is > 0 ? Math.Round(full / producedQty.Value, 4) : null,
            frozen ? order.UnpricedCount!.Value : lines.Count(c => c.UnvaluedQty > 0 && c.EstimateSource == UnitCostSources.None), snapshot,
            // KX (FR-017.10): the split, only on an order produced with extras (null - and omitted - otherwise, R4).
            order.ExtrasChargedCost is { } charged ? Math.Round(full - charged, 2) : null,
            order.ExtrasChargedCost is { } c2 ? Math.Round(c2, 2) : null,
            order.ExtrasChargedCost is not null ? Math.Round(order.OverheadCost ?? 0, 2) : null);
    }

    public static ProductionReportMoney Money(
        PurchaseOrderRef? po, IReadOnlyList<PurchaseOrderLineRef> poLines, IReadOnlyDictionary<Guid, decimal> shares, bool poHasShares,
        Func<Guid, string> name)
    {
        if (po is null)
        {
            return new ProductionReportMoney([], 0, 0, 0, 0);
        }

        // FIX-4 (M3): the whole PO only when the PO has no share rows at all (pre-FIX-2 data); an order with a 0 share
        // (or none of its own on a shared PO) gets nothing, so the plan counts the PO once.
        bool wholePo = !poHasShares;
        bool poOpen = po.Status is "Draft" or "Sent" or "PartiallyReceived";
        List<PurchaseOrderLineRef> mine = [.. poLines.Where(l => wholePo || shares.GetValueOrDefault(l.ProductId) > 0)];
        decimal Share(PurchaseOrderLineRef l) => wholePo ? l.Quantity : shares.GetValueOrDefault(l.ProductId);
        decimal Factor(PurchaseOrderLineRef l) => l.Quantity > 0 ? Share(l) / l.Quantity : 0;

        List<ProductionReportMoneyLine> lines = [.. mine.Select(l =>
        {
            decimal share = Share(l);
            decimal valuedShare = Math.Round(l.ValuedReceivedQuantity * Factor(l), 3);
            decimal? budgeted = l.EstimatedUnitCost is { } e ? Math.Round(share * e, 4) : null;
            decimal? actual = l.ActualUnitValue is { } a ? Math.Round(valuedShare * a, 4) : null;
            decimal? variance = l.EstimatedUnitCost is { } est && l.ActualUnitValue is { } act ? Math.Round(valuedShare * (act - est), 4) : null;
            return new ProductionReportMoneyLine(
                po.Id, po.Number, l.ProductId, name(l.ProductId), l.Quantity, l.ReceivedQuantity, l.EstimatedUnitCost, budgeted,
                l.ActualUnitValue, actual, variance, share, valuedShare, budgeted, variance);
        })];
        decimal stillNeeded = !poOpen ? 0 : mine.Sum(l => Math.Max(0, l.Quantity - l.ReceivedQuantity) * Factor(l) * (l.EstimatedUnitCost ?? 0));
        return new ProductionReportMoney(
            lines, lines.Sum(m => m.Budgeted ?? 0), lines.Sum(m => m.ActualValue ?? 0), lines.Sum(m => m.Variance ?? 0), Math.Round(stillNeeded, 4), wholePo);
    }
}
