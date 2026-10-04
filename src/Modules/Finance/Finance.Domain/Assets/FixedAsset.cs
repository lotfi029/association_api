using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Assets;

/// <summary>Rev. 2 table 11 - «فئات الأصول» with a default useful life (SR-7.1; 0 = never depreciated, e.g. land).</summary>
internal sealed class AssetCategory : Entity, IAuditable
{
    private AssetCategory()
    {
    }

    public string NameAr { get; private set; } = null!;
    public int DefaultLifeYears { get; private set; }

    public static AssetCategory Create(string nameAr, int defaultLifeYears)
    {
        var category = new AssetCategory();
        category.Update(nameAr, defaultLifeYears);
        return category;
    }

    public void Update(string nameAr, int defaultLifeYears)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        if (defaultLifeYears is < 0 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(defaultLifeYears), "A useful life is 0 to 50 years.");
        }

        NameAr = nameAr;
        DefaultLifeYears = defaultLifeYears;
    }

    public void SetActiveState(bool active) => SetActive(active);
}

/// <summary>
/// Rev. 2 table 12 - «الأصول الثابتة». No cash: a purchase is an ordinary approved expense (category Kind
/// AssetPurchase) linked here. Depreciation rows (<see cref="AssetDepreciation"/>) are written by the explicit monthly run
/// for completed months only (R6); <see cref="OpeningDepreciation"/> is the depreciation taken before
/// <see cref="AcquiredOn"/> for an Opening asset, so the run writes only <c>Cost − OpeningDepreciation</c> (D-9).
/// R5: an asset with no depreciation rows can be removed (soft, <c>IsActive = false</c>) - that frees its purchase link.
/// </summary>
internal sealed class FixedAsset : Entity, IAuditable
{
    private FixedAsset()
    {
    }

    public string Number { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public Guid CategoryId { get; private set; }
    public Guid FundId { get; private set; }
    public AssetSource Source { get; private set; }
    public DateOnly AcquiredOn { get; private set; }
    public decimal Cost { get; private set; }
    public decimal OpeningDepreciation { get; private set; }
    public int LifeYears { get; private set; }
    public Guid? PurchaseTransactionId { get; private set; }
    public Guid? DonorSupplierId { get; private set; }
    public string? Location { get; private set; }
    public Guid? CustodianEmployeeId { get; private set; }
    public string? Notes { get; private set; }
    public AssetStatus Status { get; private set; }
    public DateOnly? DisposedOn { get; private set; }
    public DisposalType? DisposalType { get; private set; }
    public Guid? SaleTransactionId { get; private set; }
    public string? DisposalReason { get; private set; }

    /// <summary>ROUND(cost ÷ (life × 12), 2); 0 when the asset is not depreciated.</summary>
    public decimal Monthly => LifeYears == 0 ? 0 : Math.Round(Cost / (LifeYears * 12m), 2, MidpointRounding.AwayFromZero);

    /// <summary>What the depreciation rows may add up to.</summary>
    public decimal Depreciable => Cost - OpeningDepreciation;

    public static FixedAsset Create(
        string number, string nameAr, Guid categoryId, Guid fundId, AssetSource source, DateOnly acquiredOn, decimal cost,
        decimal openingDepreciation, int lifeYears, Guid? purchaseTransactionId, Guid? donorSupplierId, string? location,
        Guid? custodianEmployeeId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        var asset = new FixedAsset { Number = number, Source = source, Status = AssetStatus.Active };
        asset.SetCore(nameAr, categoryId, fundId, acquiredOn, cost, source == AssetSource.Opening ? openingDepreciation : 0, lifeYears);
        asset.PurchaseTransactionId = purchaseTransactionId;
        asset.DonorSupplierId = donorSupplierId;
        asset.Location = location;
        asset.CustodianEmployeeId = custodianEmployeeId;
        asset.Notes = notes;
        return asset;
    }

    /// <summary>Name, location, custodian and notes - any time while Active.</summary>
    public void UpdateDetails(string nameAr, string? location, Guid? custodianEmployeeId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        NameAr = nameAr;
        Location = location;
        CustodianEmployeeId = custodianEmployeeId;
        Notes = notes;
    }

    /// <summary>Cost, date, life, category and fund - only while no depreciation row exists (the caller checks, 409).</summary>
    public void UpdateCore(Guid categoryId, Guid fundId, DateOnly acquiredOn, decimal cost, decimal openingDepreciation, int lifeYears) =>
        SetCore(NameAr, categoryId, fundId, acquiredOn, cost, Source == AssetSource.Opening ? openingDepreciation : 0, lifeYears);

    private void SetCore(string nameAr, Guid categoryId, Guid fundId, DateOnly acquiredOn, decimal cost, decimal openingDepreciation, int lifeYears)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameAr);
        if (cost <= 0 || openingDepreciation < 0 || openingDepreciation > cost)
        {
            throw new ArgumentOutOfRangeException(nameof(cost), "Cost is positive and opening depreciation is between 0 and cost.");
        }

        if (lifeYears is < 0 or > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(lifeYears), "A useful life is 0 to 50 years.");
        }

        NameAr = nameAr;
        CategoryId = categoryId;
        FundId = fundId;
        AcquiredOn = acquiredOn;
        Cost = cost;
        OpeningDepreciation = openingDepreciation;
        LifeYears = lifeYears;
    }

    public void MarkDisposed(DateOnly date, DisposalType type, Guid? saleTransactionId, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Status != AssetStatus.Active)
        {
            throw new InvalidOperationException("Only an Active asset can be disposed of.");
        }

        Status = AssetStatus.Disposed;
        DisposedOn = date;
        DisposalType = type;
        SaleTransactionId = saleTransactionId;
        DisposalReason = reason;
    }

    public void Restore()
    {
        if (Status != AssetStatus.Disposed)
        {
            throw new InvalidOperationException("Only a disposed asset can be restored.");
        }

        Status = AssetStatus.Active;
        DisposedOn = null;
        DisposalType = null;
        SaleTransactionId = null;
        DisposalReason = null;
    }

    /// <summary>R5: removed by mistake before any depreciation - soft delete (BR-007).</summary>
    public void Remove() => SetActive(false);
}

/// <summary>Rev. 2 table 13: one month of one asset's depreciation. PK (AssetId, Year, Month) makes the run idempotent.
/// Inserted by the run, deleted only by "undo the latest run". Not an <c>Entity</c>.</summary>
internal sealed class AssetDepreciation
{
    private AssetDepreciation()
    {
    }

    public Guid AssetId { get; private set; }
    public int Year { get; private set; }
    public int Month { get; private set; }
    public decimal Amount { get; private set; }
    public decimal AccumulatedAfter { get; private set; }
    public Guid RunId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static AssetDepreciation Create(Guid assetId, int year, int month, decimal amount, decimal accumulatedAfter, Guid runId, DateTime nowUtc)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "A depreciation row is positive.");
        }

        return new AssetDepreciation
        {
            AssetId = assetId,
            Year = year,
            Month = month,
            Amount = amount,
            AccumulatedAfter = accumulatedAfter,
            RunId = runId,
            CreatedAtUtc = nowUtc,
        };
    }
}
