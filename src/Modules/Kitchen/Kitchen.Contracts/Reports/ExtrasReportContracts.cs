using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

/// <summary>KX (FR-017.15, plan §3.7): the extras report - one row per (meal, material, reason, charge) over the extras
/// requested in the period. <see cref="Reason"/>: SponsorTaste | MoreBeneficiaries | RecipeShortfall | Packaging | Other;
/// <see cref="Charge"/>: Production | KitchenOverhead. <c>export=true</c> needs <c>Kitchen.Reports.Export</c> (5000 rows);
/// <c>format=csv</c> with it returns the CSV.</summary>
public sealed record GetExtrasReportQuery(
    Guid? KitchenId, Guid? MealId, Guid? SponsorId, string? Reason, string? Charge, DateOnly? FromDate, DateOnly? ToDate,
    int Page = 0, int PageSize = 50, bool Export = false) : IQuery<ExtrasReportPage>;

/// <summary><see cref="Extras"/>, <see cref="Quantity"/> and <see cref="Value"/> count the APPROVED extras (the ones that
/// moved or will move stock and cost). <see cref="ReceivedAfterClose"/> (C7, «مستلم بعد الإغلاق»), <see cref="ClosedShort"/>
/// and <see cref="PurchaseCancelled"/> count the extras of the row with that source status, whatever their own status.
/// <see cref="SuggestRecipeUpdate"/> (X-D11) - 3 or more approved extras of this material on this meal within the 30 days
/// before the period's end: «اقتراح تحديث الوصفة». <see cref="Value"/> is null without <c>Kitchen.Costing.View</c>.</summary>
public sealed record ExtrasReportRow(
    Guid MealId, string MealNameAr, Guid ProductId, string ProductNameAr, string? UnitNameAr, string Reason, string Charge,
    int Extras, decimal Quantity, decimal? Value, int ReceivedAfterClose, int ClosedShort, int PurchaseCancelled, bool SuggestRecipeUpdate);

public sealed record ExtrasReportPage(
    IReadOnlyList<ExtrasReportRow> Items, int TotalCount, int TotalExtras, decimal TotalQuantity, decimal? TotalValue);

/// <summary>KX (X-D11): a meal's materials asked for as an extra 3+ times (approved) in the last 30 days - a suggestion to
/// update its recipe (BR-018: never applied automatically).</summary>
public sealed record FrequentExtraItem(Guid ProductId, string ProductNameAr, int Count);
