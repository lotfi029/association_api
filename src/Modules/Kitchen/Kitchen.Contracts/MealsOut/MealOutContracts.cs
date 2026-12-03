using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.MealsOut;

// KV2-K8 (BRD §13, §14): ready meals (one batch per run), meal distributions (Beneficiaries / Destination / Bulk / Sponsor; Draft → Approved
// → Dispatched → Delivered, or Cancelled) and meal waste.

/// <summary>MB-2/MB-8: produced = distributed + wasted + remaining; status Available / Expired / Depleted.</summary>
public sealed record MealBatchSummary(
    Guid Id, string Number, Guid KitchenId, Guid SeasonId, Guid MealId, string? MealNameAr, Guid LineId, string? LineNumber, Guid RequestId,
    Guid? SponsorSupplierId, DateTime ProducedAtUtc, DateTime UseByUtc, int Produced, int Distributed, int Wasted, int Remaining, decimal? UnitCost,
    string Status, decimal HoursLeft, decimal? MaterialsUnitCost = null, decimal? OtherUnitCost = null);

public sealed record GetMealBatchesQuery(Guid? KitchenId, Guid? MealId, Guid? LineId, string? Status, int? ExpiringWithinHours) : IQuery<IReadOnlyList<MealBatchSummary>>;

public sealed record GetMealBatchQuery(Guid Id) : IQuery<MealBatchSummary>;

/// <summary>MSP: <c>SupplierId</c> is the donor who receives the line (Sponsor mode only, never a vendor).</summary>
public sealed record NewMealDistributionLine(Guid MealId, Guid? FamilyId, int Quantity, Guid? OverrideBatchId, Guid? SupplierId = null);

/// <summary>MD-2/MD-4: kitchen + season (default: the kitchen's Active one), mode, the destination (Destination mode) or a
/// recipient note (Bulk), the planned date and the lines. MSP: the old «الطريقة» (method) is gone - a client that still sends it is
/// ignored.</summary>
public sealed record CreateMealDistributionCommand(
    Guid KitchenId, Guid? SeasonId, string Mode, Guid? DestinationId, string? RecipientNote, DateOnly PlannedDate,
    IReadOnlyList<NewMealDistributionLine> Lines) : ICommand<Guid>;

public sealed record ApproveMealDistributionCommand(Guid Id) : ICommand;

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
    Guid Id, string Number, Guid KitchenId, Guid SeasonId, string Mode, Guid? DestinationId, string? DestinationNameAr, string? RecipientNote,
    DateOnly PlannedDate, DateOnly? ActualDate, string Status, string? ReceiverName, string? ShortfallReason, string? CancelReason, DateTime? DispatchedAtUtc,
    int Requested, int Dispatched, int? Delivered, IReadOnlyList<MealDistributionLineItem> Lines, string? ProofFileName);

/// <summary>MSP: <c>SupplierId</c> = the distributions with a line for that sponsor.</summary>
public sealed record GetMealDistributionsQuery(Guid? KitchenId, string? Status, string? Mode, Guid? SupplierId = null) : IQuery<IReadOnlyList<MealDistributionSummary>>;

public sealed record GetMealDistributionQuery(Guid Id) : IQuery<MealDistributionSummary>;

/// <summary>MB-7: meal waste (<c>KMX_</c>) of one batch: Expired / Spoiled / Leftover / Other.</summary>
public sealed record CreateMealWasteCommand(Guid MealBatchId, int Quantity, string Reason, string? Notes) : ICommand<Guid>;

public sealed record MealWasteSummary(
    Guid Id, string Number, Guid KitchenId, Guid MealBatchId, string? BatchNumber, Guid? LineId, int Quantity, string Reason, string? Notes, Guid? EmployeeId,
    Guid? SourceDistributionId, DateTime CreatedAtUtc);

public sealed record GetMealWasteQuery(Guid? KitchenId, Guid? MealBatchId) : IQuery<IReadOnlyList<MealWasteSummary>>;

/// <summary>MB-6 (Development only): the expiry job's logic as of an instant.</summary>
public sealed record RunMealExpiryCommand(DateTime AsOfUtc) : ICommand<int>;

/// <summary>KW2/AF-K2 (BRD MD-8): the optional delivery proof - one file per distribution, attached once it is Dispatched or
/// Delivered (a replacement keeps the old file on disk, BR-007). .jpg/.jpeg/.png/.pdf, at most 10 MB, content checked against
/// the extension (<c>FileSignatures</c>).</summary>
public sealed record UploadMealDistributionProofCommand(Guid Id, byte[]? Content, string? FileName) : ICommand;

public sealed record MealDistributionProofFile(string FileName, string ContentType, string FullPath);

public sealed record GetMealDistributionProofQuery(Guid Id) : IQuery<MealDistributionProofFile>;
