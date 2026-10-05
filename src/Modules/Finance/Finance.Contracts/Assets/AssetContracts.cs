using BuildingBlocks.Messaging;

namespace Finance.Contracts.Assets;

// Rev. 2 §3.5 - fixed assets «الأصول الثابتة». Enum values travel as their names: Source Purchase|InKind|Opening,
// Status Active|Disposed, DisposalType Sold|Scrapped|Donated|Lost.

public sealed record AssetCategoryItem(Guid Id, string NameAr, int DefaultLifeYears, bool IsActive);

public sealed record GetAssetCategoriesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<AssetCategoryItem>>;

public sealed record CreateAssetCategoryCommand(string NameAr, int DefaultLifeYears) : ICommand<Guid>;

public sealed record UpdateAssetCategoryCommand(Guid Id, string NameAr, int DefaultLifeYears) : ICommand;

public sealed record SetAssetCategoryActiveCommand(Guid Id, bool IsActive) : ICommand;

/// <summary>
/// Create. Purchase: <see cref="PurchaseTransactionId"/> (cost, date and fund come from it; the given ones are ignored).
/// InKind: cost, date ≤ today, fund, donor?. Opening: cost, date, <see cref="OpeningDepreciation"/>. Life defaults from the
/// category when null.
/// </summary>
public sealed record CreateAssetCommand(
    string Source, string NameAr, Guid CategoryId, Guid? FundId, DateOnly? AcquiredOn, decimal? Cost, decimal? OpeningDepreciation,
    int? LifeYears, Guid? PurchaseTransactionId, Guid? DonorSupplierId, string? Location, Guid? CustodianEmployeeId, string? Notes) : ICommand<Guid>;

/// <summary>Name, location, custodian and notes any time while Active; category, fund, date, cost, opening depreciation
/// and life only while no depreciation row exists (409 <c>Asset.HasDepreciation</c>). A Purchase asset's cost, date and
/// fund stay its purchase's.</summary>
public sealed record UpdateAssetCommand(
    Guid Id, string NameAr, Guid CategoryId, Guid FundId, DateOnly AcquiredOn, decimal Cost, decimal OpeningDepreciation, int LifeYears,
    string? Location, Guid? CustodianEmployeeId, string? Notes) : ICommand;

/// <summary>R5: an Active asset with no depreciation rows, entered by mistake - soft removed; frees its purchase.</summary>
public sealed record RemoveAssetCommand(Guid Id) : ICommand;

public sealed record DisposeAssetCommand(Guid Id, DateOnly Date, string Type, Guid? SaleTransactionId, string Reason) : ICommand<AssetDisposalResult>;

/// <summary>Book value on the disposal date; for a sale, the sale amount and the gain (positive) or loss (negative).</summary>
public sealed record AssetDisposalResult(decimal BookValue, decimal? SaleAmount, decimal? GainOrLoss);

public sealed record RestoreAssetCommand(Guid Id) : ICommand;

public sealed record AssetItem(
    Guid Id, string Number, string NameAr, Guid CategoryId, string CategoryNameAr, Guid FundId, string FundNameAr, string Source,
    DateOnly AcquiredOn, decimal Cost, decimal OpeningDepreciation, int LifeYears, decimal Monthly, decimal Accumulated, decimal BookValue,
    int? LastYear, int? LastMonth, Guid? PurchaseTransactionId, string? PurchaseNumber, Guid? DonorSupplierId, string? DonorNameAr,
    string? Location, Guid? CustodianEmployeeId, string? CustodianNameAr, string? Notes, string Status, DateOnly? DisposedOn,
    string? DisposalType, Guid? SaleTransactionId, string? DisposalReason, bool IsActive);

/// <summary>The register; <see cref="AssetRegister.TotalCost"/> etc. are over the whole filter, not the page.</summary>
public sealed record AssetRegister(IReadOnlyList<AssetItem> Items, decimal TotalCost, decimal TotalAccumulated, decimal TotalBookValue);

public sealed record GetAssetsQuery(
    Guid? CategoryId, Guid? FundId, string? Status, Guid? CustodianId, string? Search, int? Page, int? PageSize, bool Export = false)
    : IQuery<AssetRegister>;

public sealed record GetAssetQuery(Guid Id) : IQuery<AssetDetail>;

public sealed record AssetDepreciationRow(int Year, int Month, decimal Amount, decimal AccumulatedAfter, Guid RunId, DateTime CreatedAtUtc);

public sealed record AssetDetail(AssetItem Asset, IReadOnlyList<AssetDepreciationRow> Depreciation);

/// <summary>One audit row of the asset (custody, location and other changes), oldest first.</summary>
public sealed record AssetHistoryItem(DateTime AtUtc, string Action, Guid? EmployeeId, string? EmployeeNameAr, string? ChangedColumns, string? OldValues, string? NewValues);

public sealed record GetAssetHistoryQuery(Guid Id) : IQuery<IReadOnlyList<AssetHistoryItem>>;

public sealed record RunDepreciationCommand(int Year, int Month) : ICommand<DepreciationRunResult>;

public sealed record DepreciationRunLine(Guid AssetId, string Number, string NameAr, int Months, decimal Amount, decimal AccumulatedAfter);

/// <summary>The run's id, its rows and their total. A re-run of a month already run writes 0 rows (and a null run id).</summary>
public sealed record DepreciationRunResult(Guid? RunId, int Rows, decimal Total, IReadOnlyList<DepreciationRunLine> Assets);

public sealed record UndoDepreciationCommand(int Year, int Month) : ICommand<int>;

/// <summary>R2-FIX-1 (A-4): an approved, not reversed expense of an «شراء أصل» category (Kind AssetPurchase) in the caller's
/// funds that no active asset is built on yet - the asset wizard's "from a purchase" source. <see cref="MeetsMinValue"/> is
/// false below <c>Finance.Assets.MinValue</c> (creating the asset would answer 409 <c>Asset.BelowMinValue</c>).</summary>
public sealed record AssetPurchaseCandidate(
    Guid TransactionId, string Number, DateOnly Date, decimal Amount, Guid FundId, string FundNameAr, Guid? CategoryId, string? CategoryNameAr,
    string? PayeeText, string? Notes, bool MeetsMinValue);

public sealed record GetAssetPurchaseCandidatesQuery(Guid? FundId) : IQuery<IReadOnlyList<AssetPurchaseCandidate>>;
