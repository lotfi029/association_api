using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Requests;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Requests;

internal sealed class CancelMaterialRequestValidator : AbstractValidator<CancelMaterialRequestCommand>
{
    public CancelMaterialRequestValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialRequests.Cancel. Only a Submitted request can be cancelled (the
/// plan's own rule) - by definition nothing has been issued against it yet, since the first
/// issuance against a Submitted request moves it straight to PartiallyIssued, never leaves it
/// Submitted.</summary>
internal sealed class CancelMaterialRequestHandler(KitchenDbContext db, IKitchenContext kitchenContext)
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

        if (request.Status != MaterialRequestStatus.Submitted)
        {
            return Result.Failure(RequestErrors.NotSubmitted);
        }

        request.Cancel();

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
