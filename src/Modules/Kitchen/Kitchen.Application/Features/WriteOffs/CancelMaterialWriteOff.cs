using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.WriteOffs;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.WriteOffs;

internal sealed class CancelMaterialWriteOffValidator : AbstractValidator<CancelMaterialWriteOffCommand>
{
    public CancelMaterialWriteOffValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialWriteOffs.Create. KFIX-1/F12. Draft-only - a Confirmed write-off has
/// already moved real stock, matching every other confirmable document's own "nothing to reverse
/// once confirmed" shape in this module.</summary>
internal sealed class CancelMaterialWriteOffHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<CancelMaterialWriteOffCommand>
{
    public async Task<Result> HandleAsync(CancelMaterialWriteOffCommand command, CancellationToken ct = default)
    {
        MaterialWriteOff? writeOff = await db.MaterialWriteOffs.FirstOrDefaultAsync(w => w.Id == command.Id, ct);
        if (writeOff is null)
        {
            return Result.Failure(MaterialWriteOffErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, writeOff.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (writeOff.Status != DocumentStatus.Draft)
        {
            return Result.Failure(MaterialWriteOffErrors.NotDraft);
        }

        writeOff.Cancel();

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
