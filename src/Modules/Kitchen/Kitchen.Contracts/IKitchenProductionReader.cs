namespace Kitchen.Contracts;

/// <summary>KS-A2 (P14/S9): Inventory's kitchen-store overview counts the production orders still
/// waiting for a purchase - per purchase order, since a PO names its store. Implemented <c>internal</c>
/// in <c>Kitchen.Infrastructure</c>, <c>AsNoTracking</c>.</summary>
public interface IKitchenProductionReader
{
    /// <summary>AwaitingPurchase orders per purchase-order id (absent = none).</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountAwaitingPurchaseAsync(IReadOnlyCollection<Guid> purchaseOrderIds, CancellationToken ct = default);
}
