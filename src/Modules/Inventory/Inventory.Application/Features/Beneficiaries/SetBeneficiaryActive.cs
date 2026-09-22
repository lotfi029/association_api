using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Beneficiaries;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Beneficiaries;

internal sealed class SetBeneficiaryActiveValidator : AbstractValidator<SetBeneficiaryActiveCommand>
{
    public SetBeneficiaryActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Beneficiaries.ChangeStatus.</summary>
internal sealed class SetBeneficiaryActiveHandler(InventoryDbContext db) : ICommandHandler<SetBeneficiaryActiveCommand>
{
    public async Task<Result> HandleAsync(SetBeneficiaryActiveCommand command, CancellationToken ct = default)
    {
        Beneficiary? beneficiary = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (beneficiary is null)
        {
            return Result.Failure(BeneficiaryErrors.NotFound);
        }

        if (command.IsActive)
        {
            beneficiary.Activate();
        }
        else
        {
            beneficiary.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
