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

internal sealed class CancelMaterialReturnValidator : AbstractValidator<CancelMaterialReturnCommand>
{
    public CancelMaterialReturnValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialReturns.Cancel. Draft-only - nothing has moved stock yet at Draft, so
/// there is nothing to reverse.</summary>
internal sealed class CancelMaterialReturnHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<CancelMaterialReturnCommand>
{
    public async Task<Result> HandleAsync(CancelMaterialReturnCommand command, CancellationToken ct = default)
    {
        KitchenMaterialReturn? materialReturn = await db.KitchenMaterialReturns.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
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

        materialReturn.Cancel();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
