using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Hr.Contracts.Lookups;
using Hr.Domain;
using Hr.Infrastructure;
using SharedKernel;

namespace Hr.Application.Features.Lookups;

internal sealed class CreateContractTypeValidator : AbstractValidator<CreateContractTypeCommand>
{
    public CreateContractTypeValidator() => RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
}

/// <summary>Settings.Update.</summary>
internal sealed class CreateContractTypeHandler(HrDbContext db) : ICommandHandler<CreateContractTypeCommand, int>
{
    public async Task<Result<int>> HandleAsync(CreateContractTypeCommand command, CancellationToken ct = default)
    {
        Result<ContractType> contractTypeResult = ContractType.Create(command.NameAr).AddTo(db.ContractTypes);
        if (contractTypeResult.IsFailure)
        {
            return contractTypeResult.Error;
        }

        ContractType contractType = contractTypeResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(contractType.Id);
    }
}
