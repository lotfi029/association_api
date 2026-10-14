using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Extras;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

internal sealed class RejectProductionExtraValidator : AbstractValidator<RejectProductionExtraCommand>
{
    public RejectProductionExtraValidator() =>
        RuleFor(c => c.Note).MaximumLength(500).WithMessage("ملاحظة الرفض بحد أقصى 500 حرف.");
}

/// <summary>KX (FR-017.13, R1): <c>Kitchen.Extras.Approve</c>, the same scope and lock order as approve. A rejection needs a
/// note (400 <c>Extra.RejectNoteRequired</c>); nothing was reserved, so nothing is released - the extra stays in the history
/// and changes no stock or cost.</summary>
internal sealed class RejectProductionExtraHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<RejectProductionExtraCommand>
{
    public async Task<Result> HandleAsync(RejectProductionExtraCommand command, CancellationToken ct = default)
    {
        Guid? kitchenId = await db.ProductionExtras.AsNoTracking().ApplyKitchenApprovalScope(kitchenContext, currentUser)
            .Where(e => e.Id == command.Id).Select(e => (Guid?)e.KitchenId).FirstOrDefaultAsync(ct);
        if (kitchenId is not { } kitchen)
        {
            return Result.Failure(ExtraErrors.NotFound);
        }

        Result scope = await KitchenApprovalScope.EnsureKitchenApprovalScopeAsync(db, kitchenContext, currentUser, kitchen, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        await KitchenReadinessLock.AcquireAsync(db, kitchen, ct);
        ProductionExtra? extra = await ExtraLock.LockAsync(db, command.Id, ct);
        if (extra is null)
        {
            return Result.Failure(ExtraErrors.NotFound);
        }

        Result rejected = extra.Reject(Guid.Parse(currentUser.UserId!), timeProvider.GetUtcNow().UtcDateTime, command.Note ?? string.Empty);
        if (rejected.IsFailure)
        {
            return rejected;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
