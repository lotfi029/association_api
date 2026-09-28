using BuildingBlocks.Messaging;
using Kitchen.Contracts.Production;

namespace Kitchen.Contracts.Costing;

// MC-A2 (§4): the donation-quote service «خدمة التبرع بالوجبات». C6: per meal first. C5: informational only.

/// <summary>A snapshotted line. <see cref="Kind"/>: Ingredient | Extra; <see cref="PriceSource"/>: Manual | Estimated | None;
/// <see cref="DonorProvides"/>: the donor brings it in kind (not part of the money total).</summary>
public sealed record QuoteLineItem(
    Guid Id, string Kind, Guid? ProductId, string NameAr, string? UnitAr, decimal QtyPerMeal, decimal Quantity, decimal? UnitPrice,
    decimal? ValuePerMeal, decimal? Value, string PriceSource, bool DonorProvides);

/// <summary><see cref="Status"/> is the effective status (Expired when a Draft or Sent quote is past ValidUntil).</summary>
public sealed record QuoteSummary(
    Guid Id, string Number, Guid MealId, string MealNameAr, int Servings, string Mode, string Status, DateOnly ValidUntil,
    Guid? DonorSupplierId, string? DonorNameAr, decimal PerMealTotal, decimal Total, decimal MoneyTotal, decimal? AgreedAmount,
    Guid? ProductionOrderId, Guid? KitchenId, Guid? SeasonId, DateTime CreatedAtUtc);

public sealed record QuoteDetail(
    QuoteSummary Summary, string? DonorPhone, string? Notes, decimal InKindTotal, int UnpricedCount, int YieldServings, int Batches,
    int ServingsCooked, int ExtraServings, IReadOnlyList<QuoteLineItem> Lines, string? ProductionOrderNumber);

public sealed record GetDonationQuotesQuery(string? Status, Guid? KitchenId) : IQuery<IReadOnlyList<QuoteSummary>>;

public sealed record GetDonationQuoteQuery(Guid Id) : IQuery<QuoteDetail>;

/// <summary>A registered donor (<see cref="DonorSupplierId"/>) or a walk-in (<see cref="DonorNameAr"/> + <see cref="DonorPhone"/>,
/// created as a Suppliers donor on accept). Mixed mode: <see cref="DonorProvidesProductIds"/> are the ingredients the donor
/// brings in kind.</summary>
public sealed record CreateDonationQuoteCommand(
    Guid MealId, int Servings, string Mode, DateOnly ValidUntil, Guid? KitchenId, Guid? SeasonId, Guid? DonorSupplierId, string? DonorNameAr,
    string? DonorPhone, string? Notes, IReadOnlyList<Guid>? DonorProvidesProductIds) : ICommand<Guid>;

/// <summary>Draft only; the lines are re-snapshotted.</summary>
public sealed record UpdateDonationQuoteCommand(
    Guid Id, Guid MealId, int Servings, string Mode, DateOnly ValidUntil, Guid? KitchenId, Guid? SeasonId, Guid? DonorSupplierId,
    string? DonorNameAr, string? DonorPhone, string? Notes, IReadOnlyList<Guid>? DonorProvidesProductIds) : ICommand;

public sealed record SendDonationQuoteCommand(Guid Id) : ICommand;

/// <summary>A new walk-in donor to create in Suppliers (matched on phone first). <see cref="SupplierType"/>:
/// DonorIndividual | DonorOrganisation.</summary>
public sealed record NewDonor(string NameAr, string? Phone, string SupplierType);

/// <summary>FIX-2 (B11): <see cref="KitchenId"/> is used when the quote has none (a kitchen is required - its Active season
/// is stamped on the quote).</summary>
public sealed record AcceptDonationQuoteCommand(Guid Id, decimal? AgreedAmount, Guid? DonorSupplierId, NewDonor? CreateDonor, Guid? KitchenId = null)
    : ICommand<Guid>;

public sealed record DeclineDonationQuoteCommand(Guid Id) : ICommand;

/// <summary>Through the KS production-requests flow with sponsor = the donor.</summary>
public sealed record ConvertDonationQuoteCommand(Guid Id, Guid KitchenId, DateOnly ProductionDate, Guid? StoreWarehouseId)
    : ICommand<ProductionRequestResult>;

/// <summary>The Arabic A4 quote's text; the web lays it out with the association header.</summary>
public sealed record QuotePrint(QuoteDetail Quote, string TitleAr, IReadOnlyList<string> ParagraphsAr, DateOnly PrintedOn);

public sealed record GetDonationQuotePrintQuery(Guid Id) : IQuery<QuotePrint>;

// MC-A2 (§5): the admin dashboard «لوحة تكلفة الوجبات».

/// <summary>Actual = consumption at batch values + the estimated value of unvalued donations + the order's extras (C3);
/// per serving = servings-weighted (Σ cost ÷ Σ servings). <see cref="DonatedValueShare"/>: % of the actual cost covered
/// by donated (unvalued) goods.</summary>
public sealed record CostingKpis(
    IReadOnlyList<Guid> SeasonIds, decimal ServingsProduced, decimal? AvgActualPerServing, decimal? StandardPerServing, decimal? VariancePercent,
    int MealsWithUnpriced, decimal? DonatedValueShare);

public sealed record CostingMealRow(
    Guid MealId, string MealNameAr, IReadOnlyList<string> SponsorsAr, int Orders, decimal Servings, decimal StandardPerServing,
    decimal? ActualPerServing, IReadOnlyList<decimal> Last5PerServing, decimal? VariancePercent, int UnpricedCount);

public sealed record RunningOrderRow(
    Guid OrderId, string Number, string MealNameAr, string Status, int Servings, decimal EstimatedCost, decimal EstimatedPerServing,
    decimal MoneyStillNeeded);

public sealed record CostDriverRow(Guid ProductId, string ProductNameAr, decimal Value, decimal SharePercent);

public sealed record PriceChangeRow(Guid ProductId, string ProductNameAr, decimal OldPrice, decimal NewPrice, DateOnly EffectiveFrom, decimal? ChangePercent, int MealsAffected);

public sealed record QuoteDashboardRow(
    Guid QuoteId, string Number, string Status, string MealNameAr, int Servings, decimal QuotedTotal, decimal? AgreedAmount, decimal? ActualSoFar);

public sealed record CostingDashboard(
    CostingKpis Kpis, IReadOnlyList<CostingMealRow> Meals, IReadOnlyList<RunningOrderRow> RunningNow, IReadOnlyList<CostDriverRow> CostDrivers,
    IReadOnlyList<PriceChangeRow> PriceChanges, IReadOnlyList<QuoteDashboardRow> Quotes);

public sealed record GetCostingDashboardQuery(Guid? KitchenId, Guid? SeasonId) : IQuery<CostingDashboard>;
