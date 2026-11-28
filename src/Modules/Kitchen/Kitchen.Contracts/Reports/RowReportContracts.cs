using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

// FIX-K3: five more row reports on the kitchen reports hub (BRD §15). Every one takes the common filter
// (IKitchenReportQuery: kitchen, season, meal, a date range on the document's own date) and optional paging; every money field
// is null without Kitchen.Costing.View. Enum fields carry the enum names (the CSV maps them to Arabic).

/// <summary>FIX-K3 «هالك الوجبات»: one row per meal-waste record (manual, the expiry job, a delivery shortfall). <see cref="Value"/>
/// = servings × the batch's unit cost.</summary>
public sealed record MealWasteReportRow(
    Guid WasteId, string Number, Guid KitchenId, string? KitchenNameAr, DateOnly Date, Guid MealId, string? MealNameAr, string BatchNumber,
    string? LineNumber, int Quantity, string Reason, decimal? Value, string? Notes);

public sealed record GetMealWasteReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<MealWasteReportRow>>, IKitchenReportQuery;

/// <summary>FIX-K3 «شطب المواد»: one row per material write-off line. The meal filter keeps write-offs of that meal's lines.</summary>
public sealed record WriteOffReportRow(
    Guid WriteOffId, string Number, Guid KitchenId, string? KitchenNameAr, DateOnly Date, string? LineNumber, string Reason, string Status, Guid ItemId,
    string? ItemNameAr, decimal Qty, decimal? Value, string? DocumentNumber);

public sealed record GetWriteOffReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<WriteOffReportRow>>, IKitchenReportQuery;

/// <summary>FIX-K3 «المرتجعات»: one row per kitchen return line (to a main warehouse). The meal filter keeps returns of that meal's
/// lines.</summary>
public sealed record ReturnReportRow(
    Guid ReturnId, string Number, Guid KitchenId, string? KitchenNameAr, DateOnly Date, string? LineNumber, string Status, Guid ItemId, string? ItemNameAr,
    decimal Qty, decimal? Value, string? Reason, string? DocumentNumber);

public sealed record GetReturnReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<ReturnReportRow>>, IKitchenReportQuery;

/// <summary>FIX-K3 «مخزون مخزن المطبخ»: one row per (kitchen, item) with stock in, or attributed from, the kitchen's store - the
/// `/api/kitchen/store` figures for every kitchen in scope. Season, meal and dates do not apply (a balance is as of now).</summary>
public sealed record StoreStockReportRow(
    Guid KitchenId, string? KitchenNameAr, string? StoreNameAr, Guid ItemId, string? ItemNameAr, decimal Qty, decimal? Rate, decimal? Value,
    decimal Attributed, decimal Shared);

public sealed record GetStoreStockReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<StoreStockReportRow>>, IKitchenReportQuery;

/// <summary>FIX-K3 «المواد الإضافية»: one row per production extra, dated by its request.</summary>
public sealed record ExtraReportRow(
    Guid ExtraId, string Number, Guid KitchenId, string? KitchenNameAr, DateOnly Date, string? LineNumber, Guid MealId, string? MealNameAr, Guid ItemId,
    string? ItemNameAr, string Kind, decimal Quantity, string Reason, string Charge, string Status, decimal? EstimatedValue);

public sealed record GetExtraReportQuery(Guid? KitchenId, Guid? SeasonId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null)
    : IQuery<IReadOnlyList<ExtraReportRow>>, IKitchenReportQuery;
