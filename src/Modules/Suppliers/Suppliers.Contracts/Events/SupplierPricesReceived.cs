using BuildingBlocks.Events;

namespace Suppliers.Contracts.Events;

/// <summary>
/// KPW (owner decision 2): raised by Inventory's purchase receipt submit, in the same save, for the lines whose
/// «تحديث سعر الصنف؟» box is ticked. <see cref="SupplierPriceLine.UnitValue"/> is per stock unit (the line's valuation rate).
/// Consumed by Suppliers' <c>SupplierPricesReceivedHandler</c>, which sets the item's last known price for that supplier
/// (any supplier type, «الجمعية» included) - never a stock or money change.
/// <para>Declared by the consumer. IDs and primitives only. Never rename, move or shrink (K0); only add nullable properties.</para>
/// </summary>
public sealed record SupplierPricesReceived(
    Guid EventId, DateTimeOffset OccurredAtUtc, Guid SupplierId, Guid ReceiptId, string ReceiptNumber,
    IReadOnlyList<SupplierPriceLine> Lines) : IIntegrationEvent;

public sealed record SupplierPriceLine(Guid ItemId, decimal UnitValue);
