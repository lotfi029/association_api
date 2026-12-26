using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Reports;

// FIX-K3: five more row reports on the kitchen reports hub (BRD §15). Every one takes the common filter
// (IKitchenReportQuery: fund, warehouse, meal, a date range on the document's own date) and optional paging; every money field
// is null without Kitchen.Costing.View. Enum fields carry the enum names (the CSV maps them to Arabic).

/// <summary>FIX-K3 «هالك الوجبات»: one row per meal-waste record (manual, the expiry job, a delivery shortfall). <see cref="Value"/>
/// = servings × the batch's unit cost.</summary>
public sealed record MealWasteReportRow(
    Guid WasteId, string Number, DateOnly Date, Guid MealId, string? MealNameAr, string BatchNumber,
    string? LineNumber, int Quantity, string Reason, decimal? Value, string? Notes);

public sealed record GetMealWasteReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null, string? Sort = null)
    : IQuery<IReadOnlyList<MealWasteReportRow>>, IKitchenReportQuery;

/// <summary>FIX-K3 «شطب المواد»: one row per material write-off line. The meal filter keeps write-offs of that meal's lines.</summary>
public sealed record WriteOffReportRow(
    Guid WriteOffId, string Number, DateOnly Date, string? LineNumber, string Reason, string Status, Guid ItemId,
    string? ItemNameAr, decimal Qty, decimal? Value, string? DocumentNumber);

public sealed record GetWriteOffReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null, string? Sort = null)
    : IQuery<IReadOnlyList<WriteOffReportRow>>, IKitchenReportQuery;

/// <summary>FIX-K3 «المرتجعات»: one row per kitchen return line (to a main warehouse). The meal filter keeps returns of that meal's
/// lines.</summary>
public sealed record ReturnReportRow(
    Guid ReturnId, string Number, DateOnly Date, string? LineNumber, string Status, Guid ItemId, string? ItemNameAr,
    decimal Qty, decimal? Value, string? Reason, string? DocumentNumber);

public sealed record GetReturnReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null, string? Sort = null)
    : IQuery<IReadOnlyList<ReturnReportRow>>, IKitchenReportQuery;

/// <summary>FIX-K3 «مخزون مخزن المطبخ»: one row per item with stock in, or attributed from, the kitchen store - the
/// `/api/kitchen/store` figures. Fund, warehouse, meal and dates do not apply (a balance is as of now).</summary>
public sealed record StoreStockReportRow(
    string? StoreNameAr, Guid ItemId, string? ItemNameAr, decimal Qty, decimal? Rate, decimal? Value,
    decimal Attributed, decimal Shared);

public sealed record GetStoreStockReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null, string? Sort = null)
    : IQuery<IReadOnlyList<StoreStockReportRow>>, IKitchenReportQuery;

/// <summary>FIX-K3 «المواد الإضافية»: one row per production extra, dated by its request.</summary>
public sealed record ExtraReportRow(
    Guid ExtraId, string Number, DateOnly Date, string? LineNumber, Guid MealId, string? MealNameAr, Guid ItemId,
    string? ItemNameAr, string Kind, decimal Quantity, string Reason, string Charge, string Status, decimal? EstimatedValue);

public sealed record GetExtraReportQuery(Guid? FundId, Guid? WarehouseId, Guid? MealId, DateOnly? From, DateOnly? To, int? Page = null, int? PageSize = null, string? Sort = null)
    : IQuery<IReadOnlyList<ExtraReportRow>>, IKitchenReportQuery;
