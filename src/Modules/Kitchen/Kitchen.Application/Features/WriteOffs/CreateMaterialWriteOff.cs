using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.WriteOffs;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using SharedKernel;

namespace Kitchen.Application.Features.WriteOffs;

internal sealed class CreateMaterialWriteOffValidator : AbstractValidator<CreateMaterialWriteOffCommand>
{
    public CreateMaterialWriteOffValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined<MaterialWriteOffReason>(r, out _))
            .WithMessage("'Reason' must be a valid write-off reason.");
    }
}

/// <summary>Kitchen.MaterialWriteOffs.Create. Header only, Draft - lines are added separately.</summary>
internal sealed class CreateMaterialWriteOffHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<CreateMaterialWriteOffCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMaterialWriteOffCommand command, CancellationToken ct = default)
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

        EnumInput.TryParseDefined(command.Reason, out MaterialWriteOffReason reason);
        string number = await DocumentNumbering.NextAsync(db, "kmw_number_seq", "KMW", 6, ct);

        Result<MaterialWriteOff> writeOffResult = MaterialWriteOff.Create(number, command.KitchenId, reason);
        if (writeOffResult.IsFailure)
        {
            return writeOffResult.Error;
        }

        MaterialWriteOff writeOff = writeOffResult.Value!;

        db.MaterialWriteOffs.Add(writeOff);
        await db.SaveChangesAsync(ct);
        return Result.Success(writeOff.Id);
    }
}
