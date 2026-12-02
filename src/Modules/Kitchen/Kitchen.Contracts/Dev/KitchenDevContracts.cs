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

/// <summary>KV2-K5 (D-13, Development only): stands in for K6/K7 so the planning rules can be proved before runs exist - adds
/// <see cref="Servings"/> produced servings to an existing line (<see cref="LineId"/>) or to a new approved request + line of
/// the meal (optionally linked to an operational plan), then runs the late-production hook. K7 re-proves the same with real runs.</summary>
public sealed record KitchenDevProductionCommand(
    Guid SeasonId, Guid MealId, Guid? OperationalPlanId, Guid? LineId, int Servings, DateOnly? PlannedDate) : ICommand<KitchenDevProductionResult>;

public sealed record KitchenDevProductionResult(Guid RequestId, Guid LineId, string LineNumber, int ProducedServings);

/// <summary>KD-8 (Development only): the kitchen never takes materials from a main warehouse any more (a request counts only
/// the kitchen store and buys the rest), but the kv2 proofs still need stock in the store through a real two-step transfer.
/// This makes one Submitted material request for the line with an ST Draft from <see cref="SourceWarehouseId"/> for what the
/// line still needs (capped by that warehouse's balance) - the pre-KD-8 transfer path, kept for proofs only.</summary>
public sealed record KitchenDevLineTransferCommand(Guid LineId, Guid SourceWarehouseId) : ICommand<Production.MaterialRequestSummary>;
