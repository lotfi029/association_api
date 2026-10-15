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

    /// <summary>KX (FR-017.8): the extra this line is for (reporting; the request-level link is
    /// <c>MaterialRequest.SourceExtraId</c>).</summary>
    public Guid? ExtraId { get; private set; }

    public static MaterialRequestLine CreateForExtra(Guid requestId, Guid productId, decimal requestedQty, Guid extraId)
    {
        MaterialRequestLine line = Create(requestId, productId, requestedQty);
        line.ExtraId = extraId;
        return line;
    }

    /// <summary>KX (R2) + KXF-1: a reduced extra asks for less - never below what was already issued, never more than it
    /// asked for (lowering only).</summary>
    public void LowerRequested(decimal requestedQty)
    {
        if (requestedQty < IssuedQty || requestedQty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedQty), "A request line can't go below its issued quantity or to zero.");
        }

        if (requestedQty > RequestedQty)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedQty), "A request line can only be lowered.");
        }

        RequestedQty = requestedQty;
    }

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
