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

internal sealed class SubmitMaterialRequestValidator : AbstractValidator<SubmitMaterialRequestCommand>
{
    public SubmitMaterialRequestValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialRequests.Submit.</summary>
internal sealed class SubmitMaterialRequestHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<SubmitMaterialRequestCommand>
{
    public async Task<Result> HandleAsync(SubmitMaterialRequestCommand command, CancellationToken ct = default)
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

        if (request.Status != MaterialRequestStatus.Draft)
        {
            return Result.Failure(RequestErrors.NotDraft);
        }

        bool hasLines = await db.MaterialRequestLines.AnyAsync(l => l.RequestId == command.Id, ct);
        if (!hasLines)
        {
            return Result.Failure(RequestErrors.NoItems);
        }

        request.Submit();

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
