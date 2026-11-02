using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.Lookups;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Lookups;

internal sealed class UpdateContractTypeValidator : AbstractValidator<UpdateContractTypeCommand>
{
    public UpdateContractTypeValidator()
    {
        RuleFor(c => c.Id).GreaterThan(0);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
    }
}

/// <summary>Settings.Update. BR-007: deactivation is a status flag, never a row delete - see
/// <see cref="UpdateJobTitleHandler"/>'s identical reasoning.</summary>
internal sealed class UpdateContractTypeHandler(HrDbContext db) : ICommandHandler<UpdateContractTypeCommand>
{
    public async Task<Result> HandleAsync(UpdateContractTypeCommand command, CancellationToken ct = default)
    {
        ContractType? contractType = await db.ContractTypes.FindAsync([command.Id], ct);
        if (contractType is null)
        {
            return Result.Failure(LookupErrors.ContractTypeNotFound);
        }

        Result updateResult = contractType.Update(command.NameAr);
        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        if (command.IsActive)
        {
            contractType.Activate();
        }
        else
        {
            contractType.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
