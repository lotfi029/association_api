using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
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
        if (request.TransferDocumentId is { } transfer)
        {
            KitchenDocInfo? doc = (await stock.GetDocumentsAsync([transfer], ct)).FirstOrDefault();
            if (doc is { Status: not ("Draft" or "Cancelled") })
            {
                return RequestErrors.NotSubmitted;
            }

            if (doc is { Status: "Draft" })
            {
                Result cancelled = await stock.CancelAsync(db, transfer, command.Reason ?? "إلغاء طلب مواد المطبخ", ct);
                if (cancelled.IsFailure)
                {
                    return cancelled;
                }
            }
        }

        Result done = request.Cancel();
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
