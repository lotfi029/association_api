using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Distributions;

public sealed record MealDistributionLineDetail(Guid Id, Guid MealId, int Qty, Guid? BeneficiaryId);

public sealed record MealDistributionSummary(Guid Id, string Number, Guid KitchenId, DateOnly Date, string Mode, string Status);

public sealed record MealDistributionDetail(
    Guid Id, string Number, Guid KitchenId, DateOnly Date, string Mode, string? RecipientNote, string Status,
    IReadOnlyList<MealDistributionLineDetail> Lines);

public sealed record GetMealDistributionsQuery(Guid? KitchenId, string? Status) : IQuery<IReadOnlyList<MealDistributionSummary>>;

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
