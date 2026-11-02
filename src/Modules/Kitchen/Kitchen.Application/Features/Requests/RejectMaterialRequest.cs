using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts.Requests;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Requests;

internal sealed class RejectMaterialRequestValidator : AbstractValidator<RejectMaterialRequestCommand>
{
    public RejectMaterialRequestValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الرفض مطلوب.");
    }
}

/// <summary>
/// Kitchen.MaterialRequests.Reject (K0 disagreement 7). An Inventory-staff action, deliberately
/// unscoped by kitchen - Inventory already sees every open request org-wide through
/// <c>IKitchenRequestReader</c>, and a kitchen-scoped check here would 404 for an InventoryManager
/// who holds this permission but staffs no kitchen (the normal case). Only a Submitted request can
/// be rejected, matching Cancel's own identical rule.
/// </summary>
#pragma warning disable AMS0002 // Inventory-staff action, deliberately unscoped by kitchen - see class doc comment above. Kitchen handler-class pragma 3/8.
internal sealed class RejectMaterialRequestHandler(KitchenDbContext db, TimeProvider timeProvider, IPurchaseOrderDirectory purchaseOrders)
    : ICommandHandler<RejectMaterialRequestCommand>
{
    public async Task<Result> HandleAsync(RejectMaterialRequestCommand command, CancellationToken ct = default)
    {
        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (request is null)
        {
            return Result.Failure(RequestErrors.NotFound);
        }

        if (request.Status != MaterialRequestStatus.Submitted)
        {
            return Result.Failure(RequestErrors.NotSubmitted);
        }

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, request.KitchenId, ct);
        Result rejectResult = request.Reject(command.Reason);
        if (rejectResult.IsFailure)
        {
            return rejectResult.Error;
        }


        // KW-A (K5): the request's AwaitingMaterials orders become MaterialsRejected.
        await ProductionReadinessService.RefreshForRequestAsync(db, purchaseOrders, request.Id, OrganizationCalendar.Today(timeProvider), ct);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
#pragma warning restore AMS0002
