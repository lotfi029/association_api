using Finance.Domain.Enums;
using SharedKernel;

namespace Finance.Domain.Assets;

/// <summary>
/// Rev. 2 table 11 - «فئات الأصول» with a default useful life (SR-7.1; 0 = never depreciated, e.g. land).
/// RAP (2026-12): retired with fixed assets - properties only, kept so the table stays mapped (BR-007) and old
/// audit rows still name the type. The app no longer reads or writes it; the EF configuration is unchanged.
/// </summary>
internal sealed class AssetCategory : Entity, IAuditable
{
    private AssetCategory()
    {
    }

    public string NameAr { get; private set; } = null!;
    public int DefaultLifeYears { get; private set; }
}

/// <summary>
/// Rev. 2 table 12 - «الأصول الثابتة». <see cref="PurchaseTransactionId"/> and <see cref="SaleTransactionId"/> point at
/// ordinary expense / income documents (ON DELETE RESTRICT).
/// RAP (2026-12): retired with fixed assets - properties only, kept so the table stays mapped (BR-007) and old
/// audit rows still name the type. The app no longer reads or writes it; the EF configuration is unchanged.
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

    /// <summary>ROUND(cost ÷ (life × 12), 2); 0 when the asset is not depreciated. Ignored by EF.</summary>
    public decimal Monthly => LifeYears == 0 ? 0 : Math.Round(Cost / (LifeYears * 12m), 2, MidpointRounding.AwayFromZero);

    /// <summary>What the depreciation rows may add up to. Ignored by EF.</summary>
    public decimal Depreciable => Cost - OpeningDepreciation;
}

/// <summary>
/// Rev. 2 table 13: one month of one asset's depreciation, PK (AssetId, Year, Month). Not an <c>Entity</c>.
/// RAP (2026-12): retired with fixed assets - properties only, kept so the table stays mapped (BR-007). The app no
/// longer reads or writes it; the EF configuration is unchanged.
/// </summary>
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
}
