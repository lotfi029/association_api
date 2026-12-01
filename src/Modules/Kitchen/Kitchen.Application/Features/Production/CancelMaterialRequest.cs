using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class CancelMaterialRequestValidator : AbstractValidator<CancelMaterialRequestCommand>
{
    public CancelMaterialRequestValidator() => RuleFor(c => c.Reason).MaximumLength(500);
}

/// <summary>SU-3: cancel a Draft or Submitted request whose transfer was not dispatched yet (its ST Draft is soft-deleted through
/// the contract) and whose purchase was not sent yet (a Draft PO is left to Inventory to cancel - the kitchen stops counting it
/// once the request is cancelled). Readiness runs.</summary>
internal sealed class CancelMaterialRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders)
    : ICommandHandler<CancelMaterialRequestCommand>
{
    public async Task<Result> HandleAsync(CancelMaterialRequestCommand command, CancellationToken ct = default)
    {
        MaterialRequest? request = await db.MaterialRequests.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (request is null)
        {
            return RequestErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        await KitchenReadinessLock.AcquireAsync(db, request.KitchenId, ct);
        Result done = await MaterialRequestCancel.CancelAsync(db, stock, purchaseOrders, request, command.Reason, ct);
        if (done.IsFailure)
        {
            return done;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, request.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>KV2-RV (15, 20): the one way a material request is cancelled - by its own command, or with its line. Only while
/// nothing is on its way: the transfer still a Draft (soft-deleted through the contract) and the purchase order absent, a Draft
/// or Cancelled (<c>Request.PurchaseLive</c> once it was sent - its receipt would arrive for a request no one counts).</summary>
internal static class MaterialRequestCancel
{
#pragma warning disable AMS0002 // KD-2: the siblings sharing this request's transfer; the caller loaded the request through its kitchen gate
    public static async Task<Result> CancelAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, MaterialRequest request, string? reason, CancellationToken ct)
    {
        if (request.Status is not (MaterialRequestStatus.Draft or MaterialRequestStatus.Submitted))
        {
            return RequestErrors.NotSubmitted;
        }

        if (request.PurchaseOrderId is { } po
            && (await purchaseOrders.GetAsync([po], ct)).FirstOrDefault() is { Status: not ("Draft" or "KitchenApproved" or "Cancelled") })
        {
            return RequestErrors.PurchaseLive;
        }

        if (request.TransferDocumentId is { } transfer)
        {
            KitchenDocInfo? doc = (await stock.GetDocumentsAsync([transfer], ct)).FirstOrDefault();
            if (doc is { Status: not ("Draft" or "KitchenApproved" or "Cancelled") })
            {
                return RequestErrors.NotSubmitted;
            }

            // KD-2: a transfer shared with a live sibling request stays - its rows for this request arrive and are
            // released to the kitchen's shared stock when it is received.
            bool shared = await db.MaterialRequests.AnyAsync(r => r.TransferDocumentId == transfer && r.Id != request.Id
                && r.Status != MaterialRequestStatus.Cancelled && r.Status != MaterialRequestStatus.Rejected, ct);
            if (doc is { Status: "Draft" } && !shared)
            {
                Result cancelled = await stock.CancelAsync(db, transfer, reason ?? "إلغاء طلب مواد المطبخ", ct);
                if (cancelled.IsFailure)
                {
                    return cancelled;
                }
            }
        }

        return request.Cancel();
    }
#pragma warning restore AMS0002
}
