using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Returns;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Returns;

internal sealed class RemoveMaterialReturnLineValidator : AbstractValidator<RemoveMaterialReturnLineCommand>
{
    public RemoveMaterialReturnLineValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialReturns.Create. A real hard delete, the same BR-007 exception as every
/// other Draft line in this module - nothing has happened to it yet.</summary>
internal sealed class RemoveMaterialReturnLineHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<RemoveMaterialReturnLineCommand>
{
    public async Task<Result> HandleAsync(RemoveMaterialReturnLineCommand command, CancellationToken ct = default)
    {
        KitchenMaterialReturnLine? line = await db.KitchenMaterialReturnLines.FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return Result.Failure(MaterialReturnErrors.LineNotFound);
        }

        KitchenMaterialReturn? materialReturn = await db.KitchenMaterialReturns.FirstOrDefaultAsync(r => r.Id == line.ReturnId, ct);
        if (materialReturn is null)
        {
            return Result.Failure(MaterialReturnErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, materialReturn.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (materialReturn.Status != DocumentStatus.Draft)
        {
            return Result.Failure(MaterialReturnErrors.NotDraft);
        }

        db.KitchenMaterialReturnLines.Remove(line);
        materialReturn.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
