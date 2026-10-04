using SharedKernel;

namespace Finance.Domain.Errors;

/// <summary>Rev. 2 §3.5: fixed assets «الأصول الثابتة» and their depreciation. Every code has an entry in both resx
/// files.</summary>
internal static class AssetErrors
{
    public static readonly Error NotFound = Error.NotFound("Asset.NotFound", "The asset was not found.");

    public static readonly Error CategoryNotFound = Error.NotFound("Asset.CategoryNotFound", "The asset category was not found.");

    public static readonly Error CategoryNameTaken = Error.Conflict("Asset.CategoryNameTaken", "Another asset category already uses this name.");

    public static readonly Error CategoryInactive = Error.Conflict("Asset.CategoryInactive", "The asset category is inactive.");

    /// <summary><c>Finance.Assets.MinValue</c> applies to every source (R5).</summary>
    public static readonly Error BelowMinValue = Error.Conflict("Asset.BelowMinValue", "The cost is below the minimum value of a fixed asset.");

    public static readonly Error PurchaseAlreadyLinked = Error.Conflict("Asset.PurchaseAlreadyLinked", "This purchase is already linked to an asset.");

    /// <summary>The purchase must be an Approved Expense of a category of kind «شراء أصول», not reversed.</summary>
    public static readonly Error NotAssetPurchase = Error.Conflict(
        "Asset.NotAssetPurchase", "The document is not an approved, unreversed asset purchase.");

    /// <summary>Cost, date, life, category and fund change only while no depreciation row exists; also a disposal dated
    /// before a month already depreciated.</summary>
    public static readonly Error HasDepreciation = Error.Conflict("Asset.HasDepreciation", "The asset already has depreciation for this period.");

    public static readonly Error NotLatestRun = Error.Conflict("Asset.NotLatestRun", "Only the latest depreciation month can be undone.");

    public static readonly Error Disposed = Error.Conflict("Asset.Disposed", "The asset has been disposed of.");

    /// <summary>R6: only a completed month (before the current one) can be depreciated.</summary>
    public static readonly Error MonthNotClosed = Error.Conflict("Asset.MonthNotClosed", "Only a completed month can be depreciated.");

    /// <summary>R5: reversing a purchase that an asset is built on.</summary>
    public static readonly Error PurchaseLinked = Error.Conflict(
        "Asset.PurchaseLinked", "An asset is built on this purchase; remove the asset before reversing it.");

    public static readonly Error NotDisposed = Error.Conflict("Asset.NotDisposed", "The asset is not disposed of.");

    /// <summary>D-34: a depreciation run exists for a month after the disposal - restoring would leave a gap in a period
    /// already run.</summary>
    public static readonly Error LaterRunExists = Error.Conflict(
        "Asset.LaterRunExists", "Depreciation has been run for a month after the disposal; the asset cannot be restored.");

    /// <summary>The sale document of a Sold disposal: an Approved Income of the asset's fund, not reversed, not linked to
    /// another asset.</summary>
    public static readonly Error SaleInvalid = Error.Conflict(
        "Asset.SaleInvalid", "The sale document must be an approved income of the asset's fund, not used by another asset.");

    public static readonly Error DateBeforeAcquired = Error.Conflict("Asset.DateBeforeAcquired", "The date is before the asset was acquired.");

    public static readonly Error NothingToUndo = Error.Conflict("Asset.NothingToUndo", "There is no depreciation month to undo.");
}
