using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class CreateBeneficiaryValidator : AbstractValidator<CreateBeneficiaryCommand>
{
    public CreateBeneficiaryValidator()
    {
        RuleFor(c => c.FullNameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.FullNameEn).MaximumLength(150);
        RuleFor(c => c.NationalId).MaximumLength(30);
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.SocialStatusId).NotEmpty();
        RuleFor(c => c.CaseTypeId).NotEmpty();
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Beneficiaries.Create. FR-BEN-001: <c>BeneficiaryNumber</c> is
/// server-generated (<c>BEN_0001</c>), never entered by hand.</summary>
internal sealed class CreateBeneficiaryHandler(BeneficiariesDbContext db, TimeProvider timeProvider)
    : ICommandHandler<CreateBeneficiaryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateBeneficiaryCommand command, CancellationToken ct = default)
    {
        if (!await db.SocialStatuses.AnyAsync(s => s.Id == command.SocialStatusId, ct))
        {
            return Result.Failure<Guid>(BeneficiaryErrors.SocialStatusNotFound);
        }

        if (!await db.CaseTypes.AnyAsync(c => c.Id == command.CaseTypeId, ct))
        {
            return Result.Failure<Guid>(BeneficiaryErrors.CaseTypeNotFound);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);

        // RV3 (INV-F14): a blank national id is "none" (null) - stored as "" it collided with the next
        // blank one on UX_Beneficiaries_NationalId (filter: NationalId IS NOT NULL) as a generic 409.
        string? nationalId = string.IsNullOrWhiteSpace(command.NationalId) ? null : command.NationalId;
        if (nationalId is not null)
        {
            bool taken = await db.Beneficiaries.AnyAsync(b => b.NationalId == nationalId && b.IsActive, ct);
            if (taken)
            {
                return Result.Failure<Guid>(BeneficiaryErrors.NationalIdTaken);
            }
        }

        string number = await DocumentNumbering.NextAsync(db, "ben_number_seq", "BEN", 4, ct);

        var beneficiary = Beneficiary.Create(
            number, command.FullNameAr, command.FullNameEn, nationalId, command.DateOfBirth, command.Phone,
            command.SocialStatusId, command.CaseTypeId, command.HouseholdSize, command.Address, command.Notes, today, today);

        db.Beneficiaries.Add(beneficiary);
        await db.SaveChangesAsync(ct);
        return Result.Success(beneficiary.Id);
    }
}
