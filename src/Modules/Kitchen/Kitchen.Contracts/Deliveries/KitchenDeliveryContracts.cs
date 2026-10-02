using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Deliveries;

public sealed record KitchenDeliveryLineDetail(
    Guid Id, Guid ProductId, Guid SourceBatchId, string? BatchNumber, DateOnly? ExpiryDate, decimal? UnitValue, decimal IssuedQty, decimal? ReceivedQty);

public sealed record KitchenDeliverySummary(
    Guid Id, string Number, Guid KitchenId, Guid WarehouseId, string SourceIssueNumber, Guid? RequestId, string Status);

public sealed record KitchenDeliveryDetail(
    Guid Id, string Number, Guid KitchenId, Guid WarehouseId, string SourceIssueNumber, Guid? RequestId, string Status,
    string? DiscrepancyReason, string? HandlerNote, IReadOnlyList<KitchenDeliveryLineDetail> Lines);

public sealed record GetKitchenDeliveriesQuery(Guid? KitchenId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<KitchenDeliverySummary>>;

public sealed record GetKitchenDeliveryQuery(Guid Id) : IQuery<KitchenDeliveryDetail>;

/// <summary><paramref name="Lines"/> is optional - an omitted line receives its own full
/// <c>IssuedQty</c> (the documented default path, matching Inventory's own
/// <c>ReceiveTransferHandler</c> precedent). <paramref name="DiscrepancyReason"/> is required only
/// when at least one line's received quantity falls short of what was issued.</summary>
public sealed record ReceiveKitchenDeliveryCommand(
    Guid DeliveryId, IReadOnlyList<ReceiveKitchenDeliveryLineInput>? Lines, string? DiscrepancyReason) : ICommand;

public sealed record ReceiveKitchenDeliveryLineInput(Guid LineId, decimal ReceivedQty);
