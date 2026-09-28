using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Deliveries;
using Kitchen.Domain.Deliveries;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Deliveries;

internal sealed class ReceiveKitchenDeliveryValidator : AbstractValidator<ReceiveKitchenDeliveryCommand>
{
    public ReceiveKitchenDeliveryValidator()
    {
        RuleFor(c => c.DeliveryId).NotEmpty();
        RuleFor(c => c.DiscrepancyReason).MaximumLength(500);
        RuleForEach(c => c.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.LineId).NotEmpty();
            line.RuleFor(l => l.ReceivedQty).GreaterThanOrEqualTo(0);
        });
    }
}

/// <summary>Kitchen.Deliveries.Receive. An omitted line defaults to its own full
/// <c>IssuedQty</c> - the documented "every line at full quantity" path (N9's own precedent: never
/// infer a null-vs-empty-list default as "zero everything"). A shortfall (any line's
/// <c>ReceivedQty &lt; IssuedQty</c>) needs a reason and writes a <c>TransitLoss</c> ledger row -
/// informational only, no stock call, matching Inventory's own transit-loss adjustment shape
/// (INV-FIX-3/H3): the goods never arrived, so there is nothing further to decrement.</summary>
internal sealed class ReceiveKitchenDeliveryHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider, IPurchaseOrderDirectory purchaseOrders)
    : ICommandHandler<ReceiveKitchenDeliveryCommand>
{
    public async Task<Result> HandleAsync(ReceiveKitchenDeliveryCommand command, CancellationToken ct = default)
    {
        KitchenDelivery? delivery = await db.KitchenDeliveries.FirstOrDefaultAsync(d => d.Id == command.DeliveryId, ct);
        if (delivery is null)
        {
            return Result.Failure(DeliveryErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, delivery.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (delivery.Status != KitchenDeliveryStatus.Pending)
        {
            return Result.Failure(DeliveryErrors.AlreadyReceived);
        }

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, delivery.KitchenId, ct);

        List<KitchenDeliveryLine> lines = await db.KitchenDeliveryLines.Where(l => l.DeliveryId == delivery.Id).ToListAsync(ct);

        Dictionary<Guid, decimal> receivedByLineId = [];
        foreach (ReceiveKitchenDeliveryLineInput input in command.Lines ?? [])
        {
            if (lines.All(l => l.Id != input.LineId))
            {
                return Result.Failure(DeliveryErrors.LineNotFound);
            }

            receivedByLineId[input.LineId] = input.ReceivedQty;
        }

        bool hasShortfall = false;
        foreach (KitchenDeliveryLine line in lines)
        {
            decimal receivedQty = receivedByLineId.TryGetValue(line.Id, out decimal explicitQty) ? explicitQty : line.IssuedQty;
            if (receivedQty > line.IssuedQty)
            {
                return Result.Failure(DeliveryErrors.ReceivedExceedsIssued);
            }

            hasShortfall |= receivedQty < line.IssuedQty;
        }

        if (hasShortfall && string.IsNullOrWhiteSpace(command.DiscrepancyReason))
        {
            return Result.Failure(DeliveryErrors.ShortfallReasonRequired);
        }

        DateOnly asOf = OrganizationCalendar.Today(timeProvider);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var employeeId = Guid.Parse(currentUser.UserId!);

        foreach (KitchenDeliveryLine line in lines)
        {
            decimal receivedQty = receivedByLineId.TryGetValue(line.Id, out decimal explicitQty) ? explicitQty : line.IssuedQty;
            line.Receive(receivedQty);

            if (receivedQty > 0)
            {
                await KitchenStockEngine.IncrementAsync(
                    db, delivery.KitchenId, line.ProductId, line.SourceBatchId, delivery.WarehouseId,
                    line.BatchNumber, line.ExpiryDate, line.UnitValue, receivedQty, asOf, ct);

                KitchenLedgerWriter.Record(
                    db, delivery.KitchenId, line.ProductId, line.SourceBatchId, delivery.WarehouseId, receivedQty,
                    KitchenStockTransactionType.Received, now, nameof(KitchenDelivery), delivery.Id, employeeId);
            }

            decimal shortfall = line.IssuedQty - receivedQty;
            if (shortfall > 0)
            {
                KitchenLedgerWriter.Record(
                    db, delivery.KitchenId, line.ProductId, line.SourceBatchId, delivery.WarehouseId, -shortfall,
                    KitchenStockTransactionType.TransitLoss, now, nameof(KitchenDelivery), delivery.Id, employeeId);
            }
        }

        delivery.Receive(command.DiscrepancyReason);

        // KW-A (K5): the delivery's own request first, then ALWAYS the whole kitchen - stock can
        // arrive through another request's delivery (the cross-delivery case).
        if (delivery.RequestId is { } requestId)
        {
            await ProductionReadinessService.RefreshForRequestAsync(db, purchaseOrders, requestId, asOf, ct);
        }

        await ProductionReadinessService.RefreshForKitchenAsync(db, purchaseOrders, delivery.KitchenId, asOf, ct);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
