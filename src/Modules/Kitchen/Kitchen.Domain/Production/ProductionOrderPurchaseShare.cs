using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>
/// FIX-2 (B2): one production order's share of one product of a purchase order - the part of that product's missing
/// quantity the order accounts for. One release can raise one purchase order for every order it targets; R1 §5 and the
/// costing dashboard's money still needed show each order its own share (share ÷ PO line quantity), so the orders of a
/// plan add up to the purchase order once. Written at release (<c>PlanReleaseService</c>), pro-rata by each order's own
/// requirement of the product with the rounding remainder on the last order; the FIX2Costing migration backfilled the
/// orders released before with the same rule. <see cref="PurchaseOrderId"/> is a bare Guid into <c>inv.PurchaseOrders</c>.
/// </summary>
internal sealed class ProductionOrderPurchaseShare : Entity
{
    private ProductionOrderPurchaseShare()
    {
    }

    private ProductionOrderPurchaseShare(Guid productionOrderId, Guid purchaseOrderId, Guid productId, decimal missingQty)
    {
        ProductionOrderId = productionOrderId;
        PurchaseOrderId = purchaseOrderId;
        ProductId = productId;
        MissingQty = missingQty;
    }

    public Guid ProductionOrderId { get; private set; }
    public Guid PurchaseOrderId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal MissingQty { get; private set; }

    public static ProductionOrderPurchaseShare Create(Guid productionOrderId, Guid purchaseOrderId, Guid productId, decimal missingQty) =>
        missingQty < 0
            ? throw new ArgumentOutOfRangeException(nameof(missingQty), "A share cannot be negative.")
            : new ProductionOrderPurchaseShare(productionOrderId, purchaseOrderId, productId, missingQty);

    /// <summary>Splits <paramref name="missing"/> across <paramref name="requirements"/> (order id → that order's own
    /// requirement of the product, in the caller's order) pro-rata, rounded to 3 decimals, the remainder on the last
    /// order. An all-zero requirement gives everything to the last order. The ONE split rule (release and backfill).
    /// FIX-4 (M3): every order gets a share (0 allowed); the remainder is clamped at 0, and any overshoot from rounding is
    /// taken off the shares, largest first, each never below 0 (FIX-6 n1), so the shares always add up to
    /// <paramref name="missing"/> exactly and never go negative.</summary>
    public static IReadOnlyList<(Guid OrderId, decimal Share)> Split(decimal missing, IReadOnlyList<(Guid OrderId, decimal Requirement)> requirements)
    {
        decimal total = requirements.Sum(r => r.Requirement);
        List<(Guid OrderId, decimal Share)> shares = [];
        decimal given = 0;
        for (int i = 0; i < requirements.Count; i++)
        {
            decimal share = i == requirements.Count - 1
                ? Math.Max(0, missing - given)
                : total > 0 ? Math.Round(missing * requirements[i].Requirement / total, 3) : 0;
            given += share;
            shares.Add((requirements[i].OrderId, share));
        }

        // FIX-6 (n1): the overshoot comes off the shares largest first, each never below 0 - one share may be too small
        // to absorb it (0.004 over 7 orders: six 0.001 shares = 0.006, overshoot 0.002). The same rule as the
        // FIX2Costing backfill.
        decimal overshoot = given - missing;
        foreach (int i in Enumerable.Range(0, shares.Count).OrderByDescending(i => shares[i].Share).ThenBy(i => i).ToList())
        {
            if (overshoot <= 0)
            {
                break;
            }

            decimal take = Math.Min(shares[i].Share, overshoot);
            shares[i] = (shares[i].OrderId, shares[i].Share - take);
            overshoot -= take;
        }

        return shares;
    }
}
