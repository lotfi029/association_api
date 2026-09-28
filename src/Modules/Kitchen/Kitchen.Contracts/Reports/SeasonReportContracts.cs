using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

// SE-A3 (R2, §5): the season sponsor report - live while the season is Active, frozen (a snapshot) after close.
// FIX-2 (D2): every money field is nullable - null unless the caller holds Kitchen.Costing.View; Quotes need
// Kitchen.DonationQuotes.View. Redacted on read (the frozen snapshot itself is never changed).

public sealed record SeasonMealCooked(Guid MealId, string MealNameAr, int Orders, decimal Servings);

public sealed record SeasonDailyServings(DateOnly Date, decimal Produced, decimal Distributed);

/// <summary>§5.1. Days active = start → close date (or today while Active), inclusive. Donated vs purchased: a receipt
/// linked to a purchase order is purchased, any other is donated.</summary>
public sealed record SeasonReportSummary(
    Guid SeasonId, string Code, string NameAr, Guid KitchenId, string KitchenNameAr, DateOnly StartDate, DateOnly EndDate, DateOnly? ClosedOn,
    int DaysActive, string Status, int StaffCount,
    decimal ServingsProduced, decimal ServingsDistributedToBeneficiaries, decimal ServingsDistributedBulk, decimal ServingsWasted,
    IReadOnlyList<WasteByReason> WastedByReason, decimal ServingsRemaining, int UniqueBeneficiaries, int BulkEvents,
    IReadOnlyList<SeasonMealCooked> Meals,
    int ReceiptCount, decimal ReceivedQuantity, decimal? ReceivedValue, int DonatedReceipts, int PurchasedReceipts,
    int PurchaseOrderCount, decimal? PurchaseEstimated, decimal? PurchaseActual,
    decimal? ActualCost, decimal? EstimatedFullCost, decimal? CostPerServingActual, decimal? CostPerServingFull,
    IReadOnlyList<SeasonDailyServings> Daily, decimal? PurchaseVariance = null);

public sealed record SeasonDeclaredRole(Guid Id, string Role, string? ContributionAr, decimal? PledgedAmount, string? Notes);

/// <summary>E5a: meals cooked under this sponsor.</summary>
public sealed record SeasonSponsorMeals(
    int Orders, decimal ServingsProduced, decimal ServingsDistributed, int BeneficiariesReached, decimal? ActualCost, decimal? EstimatedFullCost,
    IReadOnlyList<SeasonMealCooked> PerMeal);

public sealed record SeasonInKindLine(
    Guid ProductId, string ProductNameAr, decimal Received, decimal? Value, bool IsEstimated, decimal Consumed, decimal LeftOver);

/// <summary>E5b: receipts into the kitchen store from this donor during the season.</summary>
public sealed record SeasonSponsorInKind(int Receipts, IReadOnlyList<SeasonInKindLine> Lines, decimal? TotalValue);

/// <summary>FIX-2 (B1): <see cref="EstimatedValue"/> = ordered × estimate (budgeted); <see cref="ActualValue"/> = valued
/// received qty × actual unit value; <see cref="Variance"/> = valued received qty × (actual − estimate).</summary>
public sealed record SeasonPurchaseLine(
    string PurchaseOrderNumber, Guid ProductId, string ProductNameAr, decimal Quantity, decimal? EstimatedValue, decimal? ActualValue,
    decimal? ValuedQuantity = null, decimal? Variance = null);

/// <summary>Vendor purchases: purchase orders of the season supplied by this vendor.</summary>
public sealed record SeasonSponsorPurchases(
    int PurchaseOrders, IReadOnlyList<SeasonPurchaseLine> Lines, decimal? EstimatedTotal, decimal? ActualTotal, decimal? Variance = null);

/// <summary>The printable thank-you letter's text; the web adds the association header and the signature line.</summary>
public sealed record SeasonSponsorLetter(string TitleAr, IReadOnlyList<string> ParagraphsAr, DateOnly Date);

/// <summary>§5.2 one sponsor (E5 a/b/c and vendor purchases). The «بدون راعٍ» block has a null
/// <see cref="SupplierId"/> and only <see cref="Meals"/>, so the served servings add up to the summary.</summary>
public sealed record SeasonSponsorBlock(
    Guid? SupplierId, string NameAr, string? SupplierType, IReadOnlyList<SeasonDeclaredRole> Declared, SeasonSponsorMeals Meals,
    SeasonSponsorInKind InKind, SeasonSponsorPurchases Purchases, decimal? PledgedAmount, SeasonSponsorLetter? Letter,
    IReadOnlyList<SeasonQuoteLine>? Quotes = null);

/// <summary>MC-A2 (§4.2): a donation quote accepted or converted in the season, under its donor - quoted vs actual
/// (the order's full cost incl. extras once produced).</summary>
public sealed record SeasonQuoteLine(
    Guid QuoteId, string Number, string MealNameAr, int Servings, string Status, decimal QuotedTotal, decimal? AgreedAmount, decimal? ActualTotal);

/// <summary><see cref="IsFrozen"/>: read from the close-time snapshot (F9); <c>?live=true</c> (Admin) recomputes.</summary>
public sealed record SeasonReport(bool IsFrozen, DateTime? FrozenAtUtc, SeasonReportSummary Summary, IReadOnlyList<SeasonSponsorBlock> Sponsors);

public sealed record GetSeasonReportQuery(Guid SeasonId, bool Live) : IQuery<SeasonReport>;

/// <summary>One sponsor's letter; <see cref="SupplierId"/> must appear in the report.</summary>
public sealed record SeasonSponsorReport(
    bool IsFrozen, Guid SeasonId, string SeasonNameAr, string KitchenNameAr, SeasonSponsorBlock Sponsor);

public sealed record GetSeasonSponsorReportQuery(Guid SeasonId, Guid SupplierId, bool Live) : IQuery<SeasonSponsorReport>;
