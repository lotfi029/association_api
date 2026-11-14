using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Seasons;

/// <summary>SE-A1 (N1), KV2 (SE-2): <see cref="Status"/> is Planned | Active | Closed | Cancelled.</summary>
public sealed record SeasonSummary(
    Guid Id, string Code, string NameAr, Guid KitchenId, string? KitchenNameAr, DateOnly StartDate, DateOnly EndDate, string Status,
    DateTime? ClosedAtUtc);

public sealed record SeasonDetail(
    Guid Id, string Code, string NameAr, Guid KitchenId, string? KitchenNameAr, DateOnly StartDate, DateOnly EndDate, string Status,
    DateTime? ClosedAtUtc, Guid? ClosedByEmployeeId, string? CloseNotes, bool KitchenIsActive,
    string? Description = null, Guid? CarryOverToSeasonId = null, string? CancelReason = null);

public sealed record GetSeasonsQuery(Guid? KitchenId, string? Status) : IQuery<IReadOnlyList<SeasonSummary>>;

public sealed record GetSeasonQuery(Guid Id) : IQuery<SeasonDetail>;

/// <summary>N5: a new season starts Planned.</summary>
public sealed record CreateSeasonCommand(Guid KitchenId, string NameAr, DateOnly StartDate, DateOnly EndDate, string? Description = null) : ICommand<Guid>;

/// <summary>Planned only.</summary>
public sealed record UpdateSeasonCommand(Guid Id, string NameAr, DateOnly StartDate, DateOnly EndDate, string? Description = null) : ICommand;

/// <summary>KV2 (SE-6): only a season that produced nothing (no confirmed run); its open plans and lines are cancelled.</summary>
public sealed record CancelSeasonCommand(Guid Id, string Reason) : ICommand;

public sealed record CancelSeasonRequest(string Reason);

/// <summary>N6: no other Active season for the kitchen; reactivates the kitchen and its store(s).</summary>
public sealed record ActivateSeasonCommand(Guid Id) : ICommand;

/// <summary>N7/N8: only with an empty close check; deactivates the kitchen and its store(s).</summary>
/// <summary>KV2-K10 (SE-4/5, R2): <see cref="CarryOverToSeasonId"/> = another Planned season of the same kitchen - the store's
/// balance stays where it is (no movement), so it is no longer a blocker, and the kitchen and its store stay active.</summary>
public sealed record CloseSeasonCommand(Guid Id, string? Notes, Guid? CarryOverToSeasonId = null) : ICommand;

public sealed record GetSeasonCloseCheckQuery(Guid Id, bool CarryOver = false) : IQuery<SeasonCloseCheck>;

/// <summary>N7: one thing that keeps the season open, with its one-click way out.
/// <see cref="Kind"/>: OpenProductionOrder | OpenMaterialRequest | PendingDelivery | DraftWriteOff | DraftMaterialReturn |
/// DraftMealDistribution | OpenPurchaseOrder | PendingReturnReceipt (SE-A1 addition) | KitchenStock | KitchenStoreStock |
/// MealBatchRemaining.
/// <see cref="Action"/>: Cancel | Close | Receive | ConfirmOrCancel | ReturnToWarehouse | TransferToMainWarehouse |
/// DistributeOrWaste | CloseShort (FIX-1 A1: a PartiallyReceived purchase order - <c>POST .../purchase-orders/{id}/close-short</c>).</summary>
public sealed record SeasonCloseBlocker(
    string Kind, string Action, Guid? DocumentId, string? Number, string? Status,
    Guid? ProductId, string? ProductNameAr, Guid? WarehouseId, decimal? Quantity);

public sealed record SeasonCloseCheck(Guid SeasonId, bool CanClose, IReadOnlyList<SeasonCloseBlocker> Blockers);

/// <summary>SE-A3 (N2/E5c): a declared season supporter. <see cref="Role"/>: Main | Meals | InKind | Cash | Other.</summary>
public sealed record SeasonSponsorItem(
    Guid Id, Guid SeasonId, Guid SupplierId, string? SupplierNameAr, string Role, string? ContributionAr, decimal? PledgedAmount, string? Notes,
    bool IsActive);

public sealed record GetSeasonSponsorsQuery(Guid SeasonId) : IQuery<IReadOnlyList<SeasonSponsorItem>>;

public sealed record AddSeasonSponsorCommand(
    Guid SeasonId, Guid SupplierId, string Role, string? ContributionAr, decimal? PledgedAmount, string? Notes) : ICommand<Guid>;

public sealed record UpdateSeasonSponsorCommand(Guid Id, string? ContributionAr, decimal? PledgedAmount, string? Notes) : ICommand;

/// <summary>No hard delete (BR-007): a supporter is deactivated (and can be reactivated).</summary>
public sealed record SetSeasonSponsorActiveCommand(Guid Id, bool IsActive) : ICommand;
