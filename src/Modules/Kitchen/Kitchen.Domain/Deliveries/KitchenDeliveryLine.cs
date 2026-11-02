using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Deliveries;

/// <summary>Plan §1. Created by K5's event handler from the event's own line payload (ids and
/// primitives only, D-KIT-7). <see cref="ReceivedQty"/> is null until K6's Receive.</summary>
internal sealed class KitchenDeliveryLine : Entity
{
    private KitchenDeliveryLine()
    {
    }

    private KitchenDeliveryLine(
        Guid deliveryId, Guid productId, Guid sourceBatchId, string? batchNumber, DateOnly? expiryDate, decimal? unitValue, decimal issuedQty)
    {
        DeliveryId = deliveryId;
        ProductId = productId;
        SourceBatchId = sourceBatchId;
        BatchNumber = batchNumber;
        ExpiryDate = expiryDate;
        UnitValue = unitValue;
        IssuedQty = issuedQty;
    }

    public Guid DeliveryId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid SourceBatchId { get; private set; }
    public string? BatchNumber { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public decimal? UnitValue { get; private set; }
    public decimal IssuedQty { get; private set; }
    public decimal? ReceivedQty { get; private set; }

    public static Result<KitchenDeliveryLine> Create(
        Guid deliveryId, Guid productId, Guid sourceBatchId, string? batchNumber, DateOnly? expiryDate, decimal? unitValue, decimal issuedQty)
    {
        if (deliveryId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (productId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (sourceBatchId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (issuedQty <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new KitchenDeliveryLine(deliveryId, productId, sourceBatchId, batchNumber, expiryDate, unitValue, issuedQty);
    }

    /// <summary>K6. Caller validates <c>receivedQty &lt;= IssuedQty</c> before calling.</summary>
    public void Receive(decimal receivedQty) => ReceivedQty = receivedQty;
}
