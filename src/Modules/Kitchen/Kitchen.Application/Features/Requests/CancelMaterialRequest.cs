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

internal sealed class CancelMaterialRequestValidator : AbstractValidator<CancelMaterialRequestCommand>
{
    public CancelMaterialRequestValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialRequests.Cancel. KFIX-1/F6: a Draft or a Submitted request can be
/// cancelled - a Draft has no line-management path of its own to discard it otherwise (K9's own
/// auto-generated shortage requests could pile up with no way to remove one), and Submitted still
/// carries the original rule, since by definition nothing has been issued against it yet (the
/// first issuance against a Submitted request moves it straight to PartiallyIssued, never leaves
/// it Submitted). PartiallyIssued still goes through <c>Close</c>, never this. FIX-1 (A3): a cancelled request counts like
/// a rejected one - readiness moves the AwaitingMaterials orders actively linked to it to MaterialsRejected, so a
/// re-request (which supersedes links to Rejected or Cancelled requests) can take them on.</summary>
internal sealed class CancelMaterialRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : ICommandHandler<CancelMaterialRequestCommand>
{
    public async Task<Result> HandleAsync(CancelMaterialRequestCommand command, CancellationToken ct = default)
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

        if (request.Status != MaterialRequestStatus.Draft && request.Status != MaterialRequestStatus.Submitted)
        {
            return Result.Failure(RequestErrors.NotSubmitted);
        }

        // FIX-6 (n2, W2): the readiness lock is this handler's first write, so it and Produce always take it in the same order.
        await KitchenReadinessLock.AcquireAsync(db, request.KitchenId, ct);
        request.Cancel();

        await db.SaveChangesAsync(ct);
        await ProductionReadinessService.RefreshForRequestAsync(db, purchaseOrders, request.Id, OrganizationCalendar.Today(timeProvider), ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
