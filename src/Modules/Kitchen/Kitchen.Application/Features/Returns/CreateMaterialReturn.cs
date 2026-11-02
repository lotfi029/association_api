using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Returns;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using SharedKernel;

namespace Kitchen.Application.Features.Returns;

internal sealed class CreateMaterialReturnValidator : AbstractValidator<CreateMaterialReturnCommand>
{
    public CreateMaterialReturnValidator() => RuleFor(c => c.KitchenId).NotEmpty();
}

/// <summary>Kitchen.MaterialReturns.Create. Header only, Draft - lines are added separately.</summary>
internal sealed class CreateMaterialReturnHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<CreateMaterialReturnCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMaterialReturnCommand command, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, command.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "krt_number_seq", "KRT", 6, ct);
        Result<KitchenMaterialReturn> materialReturnResult = KitchenMaterialReturn.Create(number, command.KitchenId);
        if (materialReturnResult.IsFailure)
        {
            return materialReturnResult.Error;
        }

        KitchenMaterialReturn materialReturn = materialReturnResult.Value!;

        db.KitchenMaterialReturns.Add(materialReturn);
        await db.SaveChangesAsync(ct);
        return Result.Success(materialReturn.Id);
    }
}
