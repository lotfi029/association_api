using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Beneficiaries;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Inventory.Application.Features.Beneficiaries;

internal sealed class SetBeneficiaryActiveValidator : AbstractValidator<SetBeneficiaryActiveCommand>
{
    public SetBeneficiaryActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Beneficiaries.ChangeStatus.
/// <para>
/// <b>INV-FIX-4/M9:</b> reactivating a beneficiary re-enters `UX_Beneficiaries_NationalId`'s own
/// filtered scope (`IsActive`), so a national id that was free while this row was inactive can by
/// now belong to a different active beneficiary - checked up front, with a caught 23505 as a race
/// backstop (two concurrent reactivations of rows that happen to share a national id), rather than
/// leaving a real 23505 to surface as a generic `Database.UniqueViolation` (Phase 1's own global
/// mapping still catches it, but this is a codeable, expected business failure, not a coincidence
/// worth treating as a database anomaly).
/// </para>
/// </summary>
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
            if (!string.IsNullOrWhiteSpace(beneficiary.NationalId))
            {
                bool taken = await db.Beneficiaries
                    .AnyAsync(b => b.NationalId == beneficiary.NationalId && b.IsActive && b.Id != beneficiary.Id, ct);
                if (taken)
                {
                    return Result.Failure(BeneficiaryErrors.NationalIdTaken);
                }
            }

            beneficiary.Activate();
        }
        else
        {
            beneficiary.Deactivate();
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
        {
            return Result.Failure(BeneficiaryErrors.NationalIdTaken);
        }

        return Result.Success();
    }
}
