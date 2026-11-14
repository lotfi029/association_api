using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Dev;

/// <summary>KV2 (Development only, Admin): drives <c>IKitchenStockPosting</c> directly for the kv2 proofs - K3 before the
/// kitchen features that call it exist, and as a fixture helper after. Ops: transfer-request, receive, consume, waste,
/// return, cancel. Never mapped outside Development.</summary>
public sealed record KitchenDevStockCommand(
    string Op, Guid KitchenId, Guid? WarehouseId, Guid? DocumentId, IReadOnlyList<KitchenDevLine>? Lines, string? Reason) : ICommand<KitchenDevStockResult>;

/// <summary>A line: <see cref="Id"/> is the item id (post ops) or the document line id (receive).</summary>
public sealed record KitchenDevLine(Guid Id, decimal Qty);

public sealed record KitchenDevStockResult(Guid? DocumentId, string? Number, string? Status, IReadOnlyList<KitchenDevPostedLine> Lines);

public sealed record KitchenDevPostedLine(Guid DocumentLineId, Guid ItemId, decimal Qty, decimal Rate, decimal Value, decimal? SentQty);
