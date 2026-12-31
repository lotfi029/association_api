using System.Text.Json.Serialization;
using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.MealsOut;

// KV2-K8 (BRD §13, §14): ready meals (one batch per run), meal distributions (Beneficiaries / Bulk «عام» / Sponsor; KLF: Destination removed; Draft → Approved
// → Dispatched → Delivered, or Cancelled) and meal waste.

/// <summary>MB-2/MB-8: produced = distributed + wasted + remaining; status Available / Expired / Depleted. <c>IsNearExpiry</c>: it has servings
/// left and ends within the hours of the kitchen's setting (association_docs#301).</summary>
public sealed record MealBatchSummary(
    Guid Id, string Number, Guid MealId, string? MealNameAr, Guid LineId, string? LineNumber,
    Guid? SponsorSupplierId, DateTime ProducedAtUtc, DateTime UseByUtc, int Produced, int Distributed, int Wasted, int Remaining, decimal? UnitCost,
    string Status, decimal HoursLeft, decimal? MaterialsUnitCost = null, decimal? OtherUnitCost = null, string? LineNameAr = null, int InWarehouse = 0, bool IsNearExpiry = false);

public sealed record GetMealBatchesQuery(Guid? MealId, Guid? LineId, string? Status, int? ExpiringWithinHours) : IQuery<IReadOnlyList<MealBatchSummary>>;

public sealed record GetMealBatchQuery(Guid Id) : IQuery<MealBatchSummary>;

/// <summary>MSP: <c>SupplierId</c> is the donor who receives the line (Sponsor mode only, never a vendor).</summary>
/// <summary>Production rework (D10): <c>LineId</c> limits FEFO to that production line's batches.</summary>
public sealed record NewMealDistributionLine(Guid MealId, Guid? FamilyId, int Quantity, Guid? OverrideBatchId, Guid? SupplierId = null, Guid? LineId = null);

/// <summary>MD-2/MD-4: mode, a recipient note (Bulk «عام»), the planned date and the lines.</summary>
public sealed record CreateMealDistributionCommand(
    string Mode, string? RecipientNote, DateOnly PlannedDate,
    IReadOnlyList<NewMealDistributionLine> Lines) : ICommand<Guid>;


/// <summary>MD-6/MD-7: allocate batches FEFO per line (or the line's override batch, with permission) and deduct them, all or
/// nothing.</summary>
public sealed record DispatchMealDistributionCommand(Guid Id) : ICommand;

/// <summary>MD-6/MD-8: delivered per line (default: as dispatched); a shortfall needs a reason; the receiver's name.</summary>
public sealed record DeliverMealDistributionCommand(Guid Id, DateOnly? ActualDate, string? ReceiverName, IReadOnlyList<DeliveredLine>? Lines, string? ShortfallReason)
    : ICommand;

public sealed record DeliveredLine(Guid LineId, int Delivered);

public sealed record DeliverRequest(DateOnly? ActualDate, string? ReceiverName, IReadOnlyList<DeliveredLine>? Lines, string? ShortfallReason);

/// <summary>MD-9: cancel - before dispatch nothing moved; after it each allocation goes back to its batch if the batch hasn't
/// expired, else it becomes waste (a reason is required after dispatch).</summary>
public sealed record CancelMealDistributionCommand(Guid Id, string? Reason) : ICommand;

public sealed record MealDistributionReason(string? Reason);

public sealed record MealDistributionLineItem(
    Guid Id, Guid MealId, string? MealNameAr, Guid? FamilyId, int Requested, int Dispatched, int? Delivered, Guid? OverrideBatchId,
    IReadOnlyList<MealAllocationItem> Allocations, Guid? SupplierId = null, string? SupplierNameAr = null);

public sealed record MealAllocationItem(Guid BatchId, string? BatchNumber, int Qty);

public sealed record MealDistributionSummary(
    Guid Id, string Number, string Mode, string? RecipientNote,
    DateOnly PlannedDate, DateOnly? ActualDate, string Status, string? ReceiverName, string? ShortfallReason, string? CancelReason, DateTime? DispatchedAtUtc,
    int Requested, int Dispatched, int? Delivered, IReadOnlyList<MealDistributionLineItem> Lines, string? ProofFileName,
    Guid? CreatedByEmployeeId = null, DateTime? CreatedAtUtc = null);

/// <summary>MSP: <c>SupplierId</c> = the distributions with a line for that sponsor.</summary>
public sealed record GetMealDistributionsQuery(string? Status, string? Mode, Guid? SupplierId = null, bool? CreatedByMe = null) : IQuery<IReadOnlyList<MealDistributionSummary>>;

public sealed record GetMealDistributionQuery(Guid Id) : IQuery<MealDistributionSummary>;

/// <summary>MB-7: meal waste (<c>KMX_</c>) of one batch, or of a production line's batches FEFO (D10): Expired / Spoiled /
/// Leftover / Other. Exactly one of <c>MealBatchId</c> and <c>LineId</c>.
/// <c>RequestKey</c>: the <c>Idempotency-Key</c> header, never the body - a repeat is done once.</summary>
public sealed record CreateMealWasteCommand(Guid? MealBatchId, int Quantity, string Reason, string? Notes, Guid? LineId = null,
    [property: JsonIgnore] Guid? RequestKey = null)
    : ICommand<Guid>;

/// <summary>D10 «نقل إلى مخزن»: servings of a line's meals become a meal-named stock item in a warehouse, valued at the line's
/// cost per serving (one V3 adjustment in). <c>RequestKey</c>: the <c>Idempotency-Key</c> header - a repeat moves once.</summary>
public sealed record MoveMealsToWarehouseCommand(Guid LineId, int Quantity, Guid WarehouseId, string? Notes, Guid? RequestKey = null) : ICommand<MealStockMove>;

public sealed record MoveMealsToWarehouseRequest(int Quantity, Guid WarehouseId, string? Notes);

/// <summary>D10 «إرجاع للمطبخ»: servings that were moved to a warehouse come back to the line's batch (one V3 adjustment out).
/// <c>RequestKey</c>: the <c>Idempotency-Key</c> header - a repeat moves once.</summary>
public sealed record ReturnMealsToKitchenCommand(Guid LineId, int Quantity, Guid WarehouseId, string? Notes, Guid? RequestKey = null) : ICommand<MealStockMove>;

public sealed record MealStockMove(Guid LineId, Guid ItemId, Guid WarehouseId, int Quantity, Guid DocumentId, string DocumentNumber, decimal? UnitCost);

public sealed record MealWasteSummary(
    Guid Id, string Number, Guid MealBatchId, string? BatchNumber, Guid? LineId, int Quantity, string Reason, string? Notes, Guid? EmployeeId,
    Guid? SourceDistributionId, DateTime CreatedAtUtc);

public sealed record GetMealWasteQuery(Guid? MealBatchId, Guid? LineId = null, Guid? Id = null) : IQuery<IReadOnlyList<MealWasteSummary>>;

/// <summary>MB-6 (Development only): the expiry job's logic as of an instant.</summary>
public sealed record RunMealExpiryCommand(DateTime AsOfUtc) : ICommand<int>;

/// <summary>KW2/AF-K2 (BRD MD-8): the optional delivery proof - one file per distribution, attached once it is Dispatched or
/// Delivered (a replacement keeps the old file on disk, BR-007). .jpg/.jpeg/.png/.pdf, at most 10 MB, content checked against
/// the extension (<c>FileSignatures</c>).</summary>
public sealed record UploadMealDistributionProofCommand(Guid Id, byte[]? Content, string? FileName) : ICommand;

public sealed record MealDistributionProofFile(string FileName, string ContentType, string FullPath);

public sealed record GetMealDistributionProofQuery(Guid Id) : IQuery<MealDistributionProofFile>;
