using SharedKernel;

namespace Inventory.Domain.Distribution;

/// <summary>FR-DST-002. <see cref="NeedId"/> is nullable - a distribution line may or may not be
/// tied to a specific <c>BeneficiaryNeed</c> (an ad-hoc distribution has none).</summary>
internal sealed class DistributionItem : Entity, IAuditable
{
    private DistributionItem()
    {
    }

    private DistributionItem(Guid distributionId, Guid productId, Guid batchId, decimal quantity, Guid? needId)
    {
        DistributionId = distributionId;
        ProductId = productId;
        BatchId = batchId;
        Quantity = quantity;
        NeedId = needId;
    }

    public Guid DistributionId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid BatchId { get; private set; }
    public decimal Quantity { get; private set; }
    public Guid? NeedId { get; private set; }

    public static DistributionItem Create(Guid distributionId, Guid productId, Guid batchId, decimal quantity, Guid? needId)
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

        return new DistributionItem(distributionId, productId, batchId, quantity, needId);
    }
}
