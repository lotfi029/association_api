using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Production;

// KV2-K7 (BRD §11, §12, §9.1): production runs, line materials (returns, write-offs, close-out), close-short and the line card.

/// <summary>PR-2: per ingredient, what <see cref="Servings"/> servings need and what is available (the line's retained stock +
/// the store's shared stock); <see cref="MaxProducible"/> = min over ingredients of floor(available ÷ per serving).</summary>
public sealed record RunPreview(Guid LineId, int Servings, int OpenServings, int MaxProducible, IReadOnlyList<RunPreviewItem> Items);

public sealed record RunPreviewItem(
    Guid ItemId, string? ItemNameAr, decimal PerServing, decimal Planned, decimal Retained, decimal Shared, decimal Available, decimal Rate, bool IsExtra);

public sealed record GetRunPreviewQuery(Guid LineId, int? Servings) : IQuery<RunPreview>;

/// <summary>PR-1/PR-5: an ingredient's actual consumption and waste (default: the planned quantity, no waste); above the
/// variance threshold a reason is required.</summary>
public sealed record RunIngredientInput(Guid ItemId, decimal Consumed, decimal Wasted, string? VarianceReason);

public sealed record ProductionRunSummary(
    Guid Id, string Number, Guid LineId, string? LineNumber, DateOnly RunDate, DateTime StartAtUtc, DateTime EndAtUtc, decimal Hours, int Servings,
    decimal? Cost, decimal? CostPerServing, decimal? WasteCost, Guid? EmployeeId, Guid? SiDocumentId, string? SiDocumentNumber, Guid? SaDocumentId,
    string? SaDocumentNumber, Guid? BatchId, string? BatchNumber, string? Notes, IReadOnlyList<ProductionRunLineItem> Lines);

public sealed record ProductionRunLineItem(
    Guid ItemId, string? ItemNameAr, decimal Planned, decimal Consumed, decimal Wasted, decimal? Rate, decimal FromShared, string? VarianceReason);

public sealed record GetProductionRunsQuery(Guid? LineId) : IQuery<IReadOnlyList<ProductionRunSummary>>;

public sealed record GetProductionRunQuery(Guid Id) : IQuery<ProductionRunSummary>;

// ---------------------------------------------------------------- materials

public sealed record MaterialQtyInput(Guid ItemId, decimal Qty);

/// <summary>KM-2: a return to a main warehouse by V3 transfer - (a) with a line: from that line's retained stock only (KM-3);
/// (b) general: from the store's shared stock only. Created and confirmed in one step.
/// <c>RequestKey</c>: the <c>Idempotency-Key</c> header, never the body - a repeat is done once.</summary>
public sealed record CreateKitchenReturnCommand(
    Guid? LineId, Guid TargetWarehouseId, string? Reason, IReadOnlyList<MaterialQtyInput> Lines,
    [property: JsonIgnore] Guid? RequestKey = null) : ICommand<KitchenReturnSummary>;

public sealed record KitchenReturnSummary(
    Guid Id, string Number, Guid? LineId, string? LineNumber, Guid TargetWarehouseId, string? Reason, string Status,
    Guid? TransferDocumentId, string? TransferDocumentNumber, DateTime? ConfirmedAtUtc, IReadOnlyList<MaterialQtyValue> Lines);

public sealed record MaterialQtyValue(Guid ItemId, string? ItemNameAr, decimal Qty, decimal? Value);

public sealed record GetKitchenReturnsQuery(Guid? LineId, Guid? Id = null) : IQuery<IReadOnlyList<KitchenReturnSummary>>;

/// <summary>KM-4: a write-off Draft (Expired / Spoiled / Damaged / Other), optionally against a line (then it is that line's
/// waste); confirmed by the KitchenManager it posts an SA.</summary>
public sealed record CreateMaterialWriteOffCommand(Guid? LineId, string Reason, string? Notes, IReadOnlyList<MaterialQtyInput> Lines)
    : ICommand<Guid>;

public sealed record ConfirmMaterialWriteOffCommand(Guid Id) : ICommand<MaterialWriteOffSummary>;

public sealed record CancelMaterialWriteOffCommand(Guid Id) : ICommand;

public sealed record MaterialWriteOffSummary(
    Guid Id, string Number, Guid? LineId, string? LineNumber, string Reason, string? Notes, string Status, Guid? SaDocumentId,
    string? SaDocumentNumber, DateTime? ConfirmedAtUtc, IReadOnlyList<MaterialQtyValue> Lines);

public sealed record GetMaterialWriteOffsQuery(Guid? LineId, string? Status) : IQuery<IReadOnlyList<MaterialWriteOffSummary>>;

public sealed record GetMaterialWriteOffQuery(Guid Id) : IQuery<MaterialWriteOffSummary>;

// KPW (2026-12-02): «إنتاج» → «تم الإنتاج» → «إرجاع للمخزن».

/// <summary>KPW: «إنتاج» - a ready line moves to «قيد الإنتاج».</summary>
public sealed record StartProductionLineCommand(Guid LineId) : ICommand<ProductionLineSummary>;

/// <summary>KPW: «تم الإنتاج» - one run (servings, materials actually used, waste) and the line is finished; fewer servings than
/// planned are accepted («أقل من المطلوب»). What is left stays held for the line until it is returned by hand.</summary>
public sealed record FinishProductionLineCommand(Guid LineId, int Servings, IReadOnlyList<RunIngredientInput>? Ingredients, string? Notes)
    : ICommand<ProductionLineSummary>;

public sealed record FinishProductionLineRequest(int Servings, IReadOnlyList<RunIngredientInput>? Ingredients, string? Notes);

/// <summary>KPW: «إرجاع للمخزن» - leftover of a finished line goes back to the kitchen store's shared stock (any quantity up to
/// what is left). <c>RequestKey</c>: the <c>Idempotency-Key</c> header - a repeat returns once.</summary>
public sealed record ReturnLineLeftoverCommand(Guid LineId, IReadOnlyList<MaterialQtyInput> Items, Guid? RequestKey = null) : ICommand<ProductionLineSummary>;

public sealed record ReturnLineLeftoverRequest(IReadOnlyList<MaterialQtyInput> Items);

// ---------------------------------------------------------------- the line card (§9.1)

public sealed record LineCardMaterial(
    Guid ItemId, string? ItemNameAr, decimal PlannedPerServing, decimal PlannedTotal, decimal Received, decimal FromShared, decimal Returned, decimal NetIssued,
    decimal Consumed, decimal Wasted, decimal Released, decimal Retained, decimal ActualPerServing, decimal? ConsumedValue, decimal? WastedValue, bool IsExtra, string? UnitNameAr = null, string? Status = null);

/// <summary>Plan A2: one cost part of a line (<see cref="Part"/> = Recipe / Extras / Other) - estimated (approval day, extras at their
/// value when added), current (the planned quantities at today's prices) and actual (what was spent; null before production).</summary>
public sealed record LineCardCostPart(string Part, decimal? Estimated, decimal? Current, decimal? Actual);

public sealed record LineCardCost(
    decimal? EstCost, decimal? EstPerServing, decimal? ActualCost, decimal? ActualPerServing, decimal? WasteCost, decimal? ExtrasCost, decimal? OverheadExtras,
    decimal? TransitLossValue, decimal? Variance, decimal? OtherCost = null, decimal? TotalCost = null, decimal? TotalPerServing = null,
    bool PerServingEstimated = false, decimal? EstTotalCost = null, decimal? EstTotalPerServing = null, decimal? ActualTotalPerServing = null,
    decimal? CurrentCost = null, decimal? CurrentPerServing = null, IReadOnlyList<LineCardCostPart>? Parts = null);

public sealed record LineCardRun(Guid Id, string Number, DateOnly RunDate, DateTime StartAtUtc, DateTime EndAtUtc, int Servings, decimal? Cost, decimal? WasteCost, Guid? EmployeeId);

public sealed record LineCardBatch(Guid Id, string Number, int Produced, int Remaining, DateTime UseByUtc, int InWarehouse = 0);

/// <summary>REVIEW-2026-12 (H2): a purchase row also says how much Inventory could not order and why (<c>ItemInactive</c> /
/// <c>OrderNotDraft</c>) - appended, 0 / null otherwise.</summary>
public sealed record LineCardSupply(
    string Kind, string Number, string? Status, decimal Sent, decimal Received, decimal TransitLoss, decimal? TransitLossValue,
    decimal NotOrdered = 0, string? NotOrderedReason = null);

/// <summary>§9.1: live while the line is open, the frozen snapshot once it closes (<see cref="Frozen"/>).</summary>
public sealed record ProductionLineCard(
    ProductionLineSummary Line, int PlannedServings, int ProducedServings, int OpenServings,
    int OverPlan, int RunCount, DateTime? FirstRunAtUtc, DateTime? LastRunAtUtc, decimal ProductionHours, IReadOnlyList<LineCardMaterial> Materials,
    IReadOnlyList<LineCardMaterial> OneServing, LineCardCost Cost, IReadOnlyList<LineCardSupply> Supply, IReadOnlyList<LineCardRun> Runs,
    IReadOnlyList<LineCardBatch> Batches, IReadOnlyList<LineStatusItem> Timeline, bool Frozen, DateTime? FrozenAtUtc);

public sealed record GetProductionLineCardQuery(Guid LineId) : IQuery<ProductionLineCard>;
