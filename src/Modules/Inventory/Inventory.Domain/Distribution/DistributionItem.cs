using SharedKernel;

namespace Inventory.Domain.Distribution;

/// <summary>FR-DST-002. <see cref="NeedId"/> is nullable - a distribution line may or may not be
/// tied to a specific <c>BeneficiaryNeed</c> (an ad-hoc distribution has none).</summary>
internal sealed class DistributionItem : Entity, IAuditable
{
    private DistributionItem()
    {
    }

    private DistributionItem(Guid distributionId, Guid productId, Guid batchId, decimal quantity, Guid? needId, bool isBatchOverridden)
    {
        DistributionId = distributionId;
        ProductId = productId;
        BatchId = batchId;
        Quantity = quantity;
        NeedId = needId;
        IsBatchOverridden = isBatchOverridden;
    }

    public Guid DistributionId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid BatchId { get; private set; }
    public decimal Quantity { get; private set; }
    public Guid? NeedId { get; private set; }

    /// <summary>INV-FIX-1/C11. True when this line's <see cref="BatchId"/> was set by an explicit
    /// <c>Inventory.Batches.OverrideAllocation</c> caller (<c>AddDistributionItemHandler</c>'s own
    /// override path), never by FEFO. <c>ConfirmDistributionHandler</c> re-runs FEFO against
    /// current stock for every NON-overridden line before confirming (H9) - re-running it against
    /// an overridden line would silently discard the caller's own explicit choice, which is
    /// exactly what the override permission exists to make.</summary>
    public bool IsBatchOverridden { get; private set; }

    /// <summary>RV3 (INV-F4): at confirm, a line added without a need is attached to the beneficiary's one
    /// Active need for its product covering the distribution date - so the entitlement guard applies.</summary>
    public void AttachNeed(Guid needId)
    {
        if (NeedId is not null)
        {
            throw new InvalidOperationException("This line is already attached to a need.");
        }

        NeedId = needId;
    }

    public static DistributionItem Create(Guid distributionId, Guid productId, Guid batchId, decimal quantity, Guid? needId, bool isBatchOverridden = false)
    {
        if (distributionId == Guid.Empty)
        {
            throw new ArgumentException("Distribution id is required.", nameof(distributionId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (batchId == Guid.Empty)
        {
            throw new ArgumentException("Batch id is required.", nameof(batchId));
        }

        if (quantity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be positive.");
        }

        return new DistributionItem(distributionId, productId, batchId, quantity, needId, isBatchOverridden);
    }
}
