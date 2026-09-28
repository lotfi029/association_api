using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Requests;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Requests;

internal sealed class CloseMaterialRequestValidator : AbstractValidator<CloseMaterialRequestCommand>
{
    public CloseMaterialRequestValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialRequests.Cancel (D-KIT-20's own gate - Close shares Cancel's
/// permission, not a new one). Only from PartiallyIssued - a request that will never receive
/// further issues leaves the open list without pretending to be fully Issued.</summary>
internal sealed class CloseMaterialRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider, IPurchaseOrderDirectory purchaseOrders)
    : ICommandHandler<CloseMaterialRequestCommand>
{
    public async Task<Result> HandleAsync(CloseMaterialRequestCommand command, CancellationToken ct = default)
    {
        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (request is null)
        {
            return Result.Failure(RequestErrors.NotFound);
        }

        Result scopeResult = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, request.KitchenId, ct);
        if (scopeResult.IsFailure)
        {
            return Result.Failure(scopeResult.Error);
        }

        if (request.Status != MaterialRequestStatus.PartiallyIssued)
        {
            return Result.Failure(RequestErrors.NotPartiallyIssued);
        }

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, request.KitchenId, ct);
        request.Close();

        // KW-A (K5): the kitchen accepts what was issued - its orders become Ready if stock covers.
        await ProductionReadinessService.RefreshForRequestAsync(db, purchaseOrders, request.Id, OrganizationCalendar.Today(timeProvider), ct);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
