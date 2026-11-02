using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.KitchenIssues;

/// <summary>Mirrors <c>Inventory.Domain.Distribution.DistributionItem</c>'s own shape exactly,
/// including <see cref="IsBatchOverridden"/>'s H9/C11 re-run semantics at K5's Confirm.</summary>
internal sealed class KitchenIssueItem : Entity, IAuditable
{
    private KitchenIssueItem()
    {
    }

    private KitchenIssueItem(Guid issueId, Guid productId, Guid batchId, decimal quantity, bool isBatchOverridden)
    {
        IssueId = issueId;
        ProductId = productId;
        BatchId = batchId;
        Quantity = quantity;
        IsBatchOverridden = isBatchOverridden;
    }

    public Guid IssueId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid BatchId { get; private set; }
    public decimal Quantity { get; private set; }
    public bool IsBatchOverridden { get; private set; }

    public static Result<KitchenIssueItem> Create(Guid issueId, Guid productId, Guid batchId, decimal quantity, bool isBatchOverridden = false)
    {
        if (issueId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (batchId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new KitchenIssueItem(issueId, productId, batchId, quantity, isBatchOverridden);
    }
}
