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

internal sealed class RemoveMaterialWriteOffLineValidator : AbstractValidator<RemoveMaterialWriteOffLineCommand>
{
    public RemoveMaterialWriteOffLineValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialWriteOffs.Create. A real hard delete, the same BR-007 exception as a
/// Draft distribution/receipt/kitchen-issue line - nothing has happened to it yet.</summary>
internal sealed class RemoveMaterialWriteOffLineHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<RemoveMaterialWriteOffLineCommand>
{
    public async Task<Result> HandleAsync(RemoveMaterialWriteOffLineCommand command, CancellationToken ct = default)
    {
        MaterialWriteOffLine? line = await db.MaterialWriteOffLines.FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return Result.Failure(MaterialWriteOffErrors.LineNotFound);
        }

        MaterialWriteOff? writeOff = await db.MaterialWriteOffs.FirstOrDefaultAsync(w => w.Id == line.WriteOffId, ct);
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

        db.MaterialWriteOffLines.Remove(line);
        writeOff.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
