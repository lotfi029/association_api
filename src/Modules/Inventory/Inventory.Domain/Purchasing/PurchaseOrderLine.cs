using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Purchasing;

/// <summary>KS-A2 (P7): one product and quantity (18,3) &gt; 0; <see cref="ReceivedQuantity"/> counts what
/// linked receipts delivered - over-receipt is allowed and recorded.</summary>
internal sealed class PurchaseOrderLine : Entity
{
    private PurchaseOrderLine()
    {
    }

    private PurchaseOrderLine(Guid purchaseOrderId, Guid productId, decimal quantity, string? notes)
    {
        PurchaseOrderId = purchaseOrderId;
        ProductId = productId;
        Quantity = quantity;
        Notes = notes;
    }

    public Guid PurchaseOrderId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal ReceivedQuantity { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>SE-A3 (E4, N4): the estimated unit cost when the line was created (read-only information -
    /// no prices are required and no journal is posted). Null means «بلا سعر».</summary>
    public decimal? EstimatedUnitCost { get; private set; }

    public void SetEstimate(decimal? estimatedUnitCost) => EstimatedUnitCost = estimatedUnitCost;

    public static Result<PurchaseOrderLine> Create(Guid purchaseOrderId, Guid productId, decimal quantity, string? notes)
    {
        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new PurchaseOrderLine(purchaseOrderId, productId, quantity, notes);
    }

    public Result Update(decimal quantity, string? notes)
    {
        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Quantity = quantity;
        Notes = notes;

        return Result.Success();
    }

    /// <summary>+ on a confirmed receipt, - on its cancellation (never below zero).</summary>
    public void AddReceived(decimal quantity) => ReceivedQuantity = Math.Max(0, ReceivedQuantity + quantity);
}
