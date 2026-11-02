using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>
/// SE-A2 (F2): one material request an order waits on - replacing KW's single
/// <c>ProductionOrders.MaterialRequestId</c>. An order can wait on several (the release's Initial request and,
/// after its purchase order, a TopUp). Unique per (order, request). A link is never deleted: re-requesting
/// after a rejection <see cref="Supersede"/>s the link to the rejected request (inactive), so readiness looks
/// only at active links while the history stays.
/// </summary>
internal sealed class ProductionOrderRequest : Entity, IAuditable
{
    private ProductionOrderRequest()
    {
    }

    private ProductionOrderRequest(Guid productionOrderId, Guid materialRequestId)
    {
        ProductionOrderId = productionOrderId;
        MaterialRequestId = materialRequestId;
    }

    public Guid ProductionOrderId { get; private set; }
    public Guid MaterialRequestId { get; private set; }

    public static Result<ProductionOrderRequest> Create(Guid productionOrderId, Guid materialRequestId)
    {
        if (productionOrderId == Guid.Empty || materialRequestId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new ProductionOrderRequest(productionOrderId, materialRequestId);
    }

    /// <summary>The request was rejected and a new one replaces it for this order.</summary>
    public void Supersede() => SetActive(false);
}
