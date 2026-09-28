using Kitchen.Domain.Enums;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Deliveries;

/// <summary>Plan §1. Created by K5's <c>MaterialsIssuedToKitchenHandler</c>, never by a direct
/// Kitchen-side command. <see cref="SourceIssueId"/> is unique - the idempotency backstop
/// alongside the shared inbox's own dedupe. <see cref="HandlerNote"/> (K0 disagreement 8) records
/// why the handler could not update the source request's status (kitchen inactive, request already
/// terminal) - the receive-time <see cref="DiscrepancyReason"/> is a distinct field, never
/// overwritten by this note.</summary>
internal sealed class KitchenDelivery : Entity, IAuditable, ISeasonStamped
{
    private KitchenDelivery()
    {
    }

    private KitchenDelivery(
        string number, Guid kitchenId, Guid sourceIssueId, string sourceIssueNumber, Guid warehouseId, Guid? requestId, string? handlerNote)
    {
        Number = number;
        KitchenId = kitchenId;
        SourceIssueId = sourceIssueId;
        SourceIssueNumber = sourceIssueNumber;
        WarehouseId = warehouseId;
        RequestId = requestId;
        Status = KitchenDeliveryStatus.Pending;
        HandlerNote = handlerNote;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public Guid SourceIssueId { get; private set; }
    public string SourceIssueNumber { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public Guid? RequestId { get; private set; }
    public KitchenDeliveryStatus Status { get; private set; }
    public string? DiscrepancyReason { get; private set; }
    public string? HandlerNote { get; private set; }

    public static KitchenDelivery Create(
        string number, Guid kitchenId, Guid sourceIssueId, string sourceIssueNumber, Guid warehouseId, Guid? requestId, string? handlerNote)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceIssueNumber);

        if (kitchenId == Guid.Empty)
        {
            throw new ArgumentException("Kitchen id is required.", nameof(kitchenId));
        }

        if (sourceIssueId == Guid.Empty)
        {
            throw new ArgumentException("Source issue id is required.", nameof(sourceIssueId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        return new KitchenDelivery(number, kitchenId, sourceIssueId, sourceIssueNumber, warehouseId, requestId, handlerNote);
    }

    /// <summary>K6. A shortfall (any line's <c>ReceivedQty &lt; IssuedQty</c>) requires
    /// <paramref name="discrepancyReason"/> non-null - the K6 handler enforces this before
    /// calling.</summary>
    public void Receive(string? discrepancyReason)
    {
        Status = KitchenDeliveryStatus.Received;
        DiscrepancyReason = discrepancyReason;
    }
}
