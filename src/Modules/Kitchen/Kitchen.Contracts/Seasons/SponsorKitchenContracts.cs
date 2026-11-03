using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Seasons;

/// <summary>RD2 (redesign v2, P5): a sponsor's «رعاية المطبخ» tab - read only. <see cref="Meals"/> needs Kitchen.Meals.View
/// (the meals it sponsors by default, every kitchen), <see cref="Orders"/> needs Kitchen.Production.View (the last 20
/// production orders it sponsors, in the caller's kitchen scope), <see cref="Seasons"/> needs Kitchen.Seasons.View (its
/// season sponsorships, in scope, with the pledge - informational, «للعلم»). A part the caller can't see is null.</summary>
public sealed record GetSponsorKitchenSummaryQuery(Guid SupplierId) : IQuery<SponsorKitchenSummary>;

public sealed record SponsorKitchenSummary(
    IReadOnlyList<SponsorMealItem>? Meals, IReadOnlyList<SponsorOrderItem>? Orders, IReadOnlyList<SponsorSeasonItem>? Seasons);

public sealed record SponsorMealItem(Guid MealId, string Code, string NameAr, bool IsActive);

public sealed record SponsorOrderItem(
    Guid OrderId, string Number, Guid KitchenId, string KitchenNameAr, Guid MealId, string MealNameAr, int Servings,
    string Status, DateOnly? ProductionDate);

public sealed record SponsorSeasonItem(
    Guid SeasonId, string SeasonCode, string SeasonNameAr, Guid KitchenId, string KitchenNameAr, string SeasonStatus, string Role,
    string? ContributionAr, decimal? PledgedAmount, bool IsActive);
