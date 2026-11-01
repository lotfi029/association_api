using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class SetBeneficiaryActiveValidator : AbstractValidator<SetBeneficiaryActiveCommand>
{
    public SetBeneficiaryActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Beneficiaries.ChangeStatus. FAM-A1 (FAM-A0 R8): the INV-FIX-4/M9 national-id check on reactivation and
/// its 23505 mapping are gone - national ids live on the family members, unique across every status, so reactivating a
/// family can no longer clash on one. FAM-A2: reactivating needs an active head (409 <c>Family.NoActiveHead</c>).</summary>
internal sealed class SetBeneficiaryActiveHandler(BeneficiariesDbContext db) : ICommandHandler<SetBeneficiaryActiveCommand>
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
            // FAM-A4 (plan §4.5): a merged family stays inactive - its members live in the family it was merged into.
            if (beneficiary.MergedIntoId is not null)
            {
                return Result.Failure(FamilyErrors.MergedCannotActivate);
            }

            // FAM-A2 (plan §3 rule 2): a family can't become active without an active head.
            if (!await db.FamilyMembers.AnyAsync(m => m.FamilyId == beneficiary.Id && m.IsHead && m.Status == MemberStatus.Active, ct))
            {
                return Result.Failure(FamilyErrors.NoActiveHead);
            }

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
