using BuildingBlocks.Messaging;

namespace Inventory.Contracts.KitchenReturns;

public sealed record KitchenReturnReceiptItemDetail(Guid Id, Guid ProductId, Guid SourceBatchId, decimal ReturnedQty, decimal? ReceivedQty);

public sealed record KitchenReturnReceiptSummary(Guid Id, string Number, Guid WarehouseId, Guid KitchenId, string SourceReturnNumber, string Status);

public sealed record KitchenReturnReceiptDetail(
    Guid Id, string Number, Guid WarehouseId, Guid KitchenId, string SourceReturnNumber, string Status, string? DiscrepancyReason,
    IReadOnlyList<KitchenReturnReceiptItemDetail> Items);

public sealed record GetKitchenReturnReceiptsQuery(Guid? WarehouseId, Guid? KitchenId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<KitchenReturnReceiptSummary>>;

public sealed record GetKitchenReturnReceiptQuery(Guid Id) : IQuery<KitchenReturnReceiptDetail>;

/// <summary><paramref name="Items"/> is optional - an omitted item receives its own full
/// <c>ReturnedQty</c> (the documented default path, matching K6's own <c>ReceiveKitchenDelivery</c>
/// precedent). <paramref name="DiscrepancyReason"/> is required only when at least one item's
/// received quantity falls short of what was returned.</summary>
public sealed record ReceiveKitchenReturnReceiptCommand(
    Guid ReceiptId, IReadOnlyList<ReceiveKitchenReturnReceiptItemInput>? Items, string? DiscrepancyReason) : ICommand;

public sealed record ReceiveKitchenReturnReceiptItemInput(Guid ItemId, decimal ReceivedQty);
