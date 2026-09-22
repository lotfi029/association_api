using BuildingBlocks.Events;

namespace Inventory.Contracts.Events;

/// <summary>Raised by <c>LowStockJob</c>/<c>ExpiryAlertJob</c> (N9) - like every other integration
/// event in this module, zero consumers exist (no notification module, plan §5's own "dropped,
/// recorded, not faked" for `WarehouseKeeperOf`); `OutboxProcessor` treats that as a successful
/// no-op by design (H16's own precedent). IDs and primitives only in the payload (FR-INT-INV-002).</summary>
public sealed record StockBelowMinimum(Guid EventId, DateTimeOffset OccurredAtUtc, Guid ProductId, Guid WarehouseId, decimal Quantity, decimal MinimumQuantity) : IIntegrationEvent;

public sealed record StockExpiringSoon(Guid EventId, DateTimeOffset OccurredAtUtc, Guid BatchId, Guid ProductId, DateOnly ExpiryDate) : IIntegrationEvent;
