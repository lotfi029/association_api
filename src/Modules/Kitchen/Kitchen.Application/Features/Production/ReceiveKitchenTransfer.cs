using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class ReceiveKitchenTransferValidator : AbstractValidator<ReceiveKitchenTransferCommand>
{
    public ReceiveKitchenTransferValidator()
    {
        RuleFor(c => c.ShortfallReason).MaximumLength(450);
        RuleForEach(c => c.Lines).ChildRules(l => l.RuleFor(x => x.ReceivedQty).GreaterThanOrEqualTo(0).WithMessage("الكمية المستلمة لا تكون سالبة."));
    }
}

/// <summary>
/// KV2-K6 (BRD SU-2, SU-6, V5): the kitchen receives an InTransit transfer of one of its material requests into its store (V3
/// two-step receive through the contract; a shortfall needs a reason and stays on the same document as transit loss). What
/// arrived is attributed to the request's line (<c>Received</c> movements at the dispatch rate); the request becomes Fulfilled or
/// PartiallyFulfilled; readiness runs. Lock order: kitchen row → readiness lock → the contract's writes.
/// </summary>
internal sealed class ReceiveKitchenTransferHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time, ICurrentUser currentUser)
    : ICommandHandler<ReceiveKitchenTransferCommand, ReceiveTransferResult>
{
    public async Task<Result<ReceiveTransferResult>> HandleAsync(ReceiveKitchenTransferCommand command, CancellationToken ct = default)
    {
        MaterialRequest? request = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.TransferDocumentId == command.DocumentId, ct);
        if (request is null)
        {
            return SupplyErrors.TransferNotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, request.KitchenId, ct);
        Result<KitchenPostedDoc> received = await stock.ReceiveTransferAsync(
            db, command.DocumentId, command.Lines?.Select(l => new KitchenReceiveLine(l.DocumentLineId, l.ReceivedQty)).ToList(), command.ShortfallReason, ct);
        if (received.IsFailure)
        {
            return received.Error;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        // KD-2: one transfer may serve several material requests (a production request's approval sends one transfer per
        // warehouse for all its lines); each posted line belongs to the request row it was created for.
        List<MaterialRequest> requests = await db.MaterialRequests
            .Where(r => r.TransferDocumentId == command.DocumentId && r.KitchenId == request.KitchenId).ToListAsync(ct);
        List<Guid> requestIds = [.. requests.Select(r => r.Id)];
        var byId = requests.ToDictionary(r => r.Id);
        List<Guid> lineIds = [.. requests.Where(r => r.LineId != null).Select(r => r.LineId!.Value).Distinct()];
        // KV2-RV (15): a line closed or cancelled while the transfer was on its way doesn't keep what arrives - it goes to shared.
        HashSet<Guid> openLines = [.. await db.ProductionLines.Where(
                l => lineIds.Contains(l.Id) && l.Status != ProductionLineStatus.Produced && l.Status != ProductionLineStatus.ClosedShort && l.Status != ProductionLineStatus.Cancelled)
            .Select(l => l.Id).ToListAsync(ct)];
        List<MaterialRequestLine> rows = await db.MaterialRequestLines.Where(l => requestIds.Contains(l.RequestId)).ToListAsync(ct);
        foreach (KitchenPostedLine posted in received.Value!.Lines)
        {
            MaterialRequestLine? row = rows.FirstOrDefault(r => r.TransferLineId == posted.DocumentLineId)
                ?? rows.FirstOrDefault(r => r.RequestId == request.Id && r.ItemId == posted.ItemId);
            if (row is null)
            {
                continue;
            }

            row.SetReceived(row.ReceivedQty + posted.Qty);
            MaterialRequest owner = byId[row.RequestId];
            if (owner.LineId is { } lineId && posted.Qty > 0)
            {
                Result<LineMaterialMovement> movement = LineMaterialMovement.Create(
                    lineId, owner.KitchenId, posted.ItemId, LineMaterialKind.Received, posted.Qty, posted.Qty * posted.Rate, received.Value.DocumentId,
                    received.Value.Number, nameof(MaterialRequest), owner.Id, now);
                if (movement.IsFailure)
                {
                    return movement.Error;
                }

                db.LineMaterialMovements.Add(movement.Value!);
                if (!openLines.Contains(lineId) || owner.Status == MaterialRequestStatus.Cancelled)
                {
                    Result<LineMaterialMovement> released = LineMaterialMovement.Create(
                        lineId, owner.KitchenId, posted.ItemId, LineMaterialKind.Released, posted.Qty, 0, received.Value.DocumentId,
                        received.Value.Number, nameof(MaterialRequest), owner.Id, now);
                    if (released.IsFailure)
                    {
                        return released.Error;
                    }

                    db.LineMaterialMovements.Add(released.Value!);
                }
            }
        }

        foreach (MaterialRequest owner in requests.Where(r => r.Status != MaterialRequestStatus.Cancelled))
        {
            List<MaterialRequestLine> own = [.. rows.Where(r => r.RequestId == owner.Id)];
            bool purchaseDone = owner.PurchaseOrderId is null || own.All(r => r.PurchaseReceivedQty >= r.PurchaseQty);
            owner.SetFulfilment(complete: purchaseDone, any: true);
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, request.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return new ReceiveTransferResult(received.Value.DocumentId, received.Value.Number, [.. received.Value.Lines.Select(TransferLines.Item).Select(i => CostVisibility.Redact(i, CostVisibility.Visible(currentUser)))]);
    }
}
