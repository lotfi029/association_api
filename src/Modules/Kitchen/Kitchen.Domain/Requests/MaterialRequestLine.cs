using SharedKernel;

namespace Kitchen.Domain.Requests;

/// <summary>Plan §1. <see cref="IssuedQty"/> is updated ONLY by K5's integration-event handler
/// (<c>MaterialsIssuedToKitchenHandler</c>) - never by a Kitchen-side command.</summary>
internal sealed class MaterialRequestLine : Entity, IAuditable
{
    private MaterialRequestLine()
    {
    }

    private MaterialRequestLine(Guid requestId, Guid productId, decimal requestedQty)
    {
        RequestId = requestId;
        ProductId = productId;
        RequestedQty = requestedQty;
        IssuedQty = 0;
    }

    public Guid RequestId { get; private set; }
    public Guid ProductId { get; private set; }
    public decimal RequestedQty { get; private set; }
    public decimal IssuedQty { get; private set; }

    public static MaterialRequestLine Create(Guid requestId, Guid productId, decimal requestedQty)
    {
        if (requestId == Guid.Empty)
        {
            throw new ArgumentException("Request id is required.", nameof(requestId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        if (requestedQty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedQty), "Requested quantity must be positive.");
        }

        return new MaterialRequestLine(requestId, productId, requestedQty);
    }

    /// <summary>K5 only. Adds to the running issued total - never overwrites it, since more than
    /// one <c>KitchenIssue</c> may reference the same request line over time.</summary>
    public void AddIssuedQuantity(decimal quantity) => IssuedQty += quantity;
}
