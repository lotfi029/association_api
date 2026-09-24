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

internal sealed class RemoveMaterialRequestLineValidator : AbstractValidator<RemoveMaterialRequestLineCommand>
{
    public RemoveMaterialRequestLineValidator() => RuleFor(c => c.LineId).NotEmpty();
}

/// <summary>Kitchen.MaterialRequests.Create. A Draft line is a genuine BR-007 exception (a real
/// hard delete) - the same class SEC-2/H5 already made for a permission override row and N6 made
/// for a Draft receipt line: nothing has happened to it yet.</summary>
internal sealed class RemoveMaterialRequestLineHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<RemoveMaterialRequestLineCommand>
{
    public async Task<Result> HandleAsync(RemoveMaterialRequestLineCommand command, CancellationToken ct = default)
    {
        MaterialRequestLine? line = await db.MaterialRequestLines.FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return Result.Failure(RequestErrors.LineNotFound);
        }

        MaterialRequest? request = await db.MaterialRequests.FirstOrDefaultAsync(r => r.Id == line.RequestId, ct);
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

        db.MaterialRequestLines.Remove(line);
        request.MarkLinesChanged();

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
