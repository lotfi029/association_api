using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Distributions;

/// <summary>KS-A2 (P2): <see cref="SponsorNameAr"/> appended - the sponsor(s) of the batches this line was
/// allocated from once confirmed (joined with «، » when several), the meal's sponsor before that.</summary>
public sealed record MealDistributionLineDetail(Guid Id, Guid MealId, int Qty, Guid? BeneficiaryId, string? SponsorNameAr = null);

public sealed record MealDistributionSummary(Guid Id, string Number, Guid KitchenId, DateOnly Date, string Mode, string Status);

public sealed record MealDistributionDetail(
    Guid Id, string Number, Guid KitchenId, DateOnly Date, string Mode, string? RecipientNote, string Status,
    IReadOnlyList<MealDistributionLineDetail> Lines);

public sealed record GetMealDistributionsQuery(Guid? KitchenId, string? Status, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<MealDistributionSummary>>;

public sealed record GetMealDistributionQuery(Guid Id) : IQuery<MealDistributionDetail>;

/// <summary><paramref name="RecipientNote"/> is required when <paramref name="Mode"/> is Bulk
/// (the domain's own invariant).</summary>
public sealed record CreateMealDistributionCommand(Guid KitchenId, DateOnly Date, string Mode, string? RecipientNote) : ICommand<Guid>;

/// <summary><paramref name="BeneficiaryId"/> is required in Beneficiaries mode and forbidden in
/// Bulk mode - checked against the header's own Mode (never asserted by the caller).</summary>
public sealed record AddMealDistributionLineCommand(Guid DistributionId, Guid MealId, int Qty, Guid? BeneficiaryId) : ICommand<Guid>;

public sealed record RemoveMealDistributionLineCommand(Guid Id) : ICommand;

public sealed record ConfirmMealDistributionCommand(Guid Id) : ICommand;

public sealed record CancelMealDistributionCommand(Guid Id) : ICommand;

/// <summary>B1.2-6/KFIX-1 §1's own FEFO replay. <see cref="BatchNumber"/> is always <c>null</c> -
/// unlike Inventory's <c>ProductBatch</c>, <c>MealBatch</c> has no batch-number/code column
/// anywhere in this codebase, a deliberate, documented gap rather than an oversight.</summary>
public sealed record MealDistributionAllocationItem(Guid LineId, Guid MealBatchId, string? BatchNumber, int Qty);

public sealed record GetMealDistributionAllocationsQuery(Guid DistributionId) : IQuery<IReadOnlyList<MealDistributionAllocationItem>>;
