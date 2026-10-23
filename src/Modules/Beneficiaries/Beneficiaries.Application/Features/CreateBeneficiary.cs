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
        RuleFor(c => c.NationalId).MaximumLength(30);
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.SocialStatusId).NotEmpty();
        BeneficiaryClassification.CaseTypeRules(this, c => c.CaseTypeIds);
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

        Result classification = await BeneficiaryClassification.CheckAsync(db, command.CaseTypeIds, command.PriorityId, null, null, ct);
        if (classification.IsFailure)
        {
            return Result.Failure<Guid>(classification.Error);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);

        // FAM-A1: the person's identity goes on the head member (normalised); uniqueness is across every member of every
        // family, whatever their status (O3). The A2 contract takes the head explicitly.
        string? nationalId = EgyptianNationalId.Normalize(command.NationalId);
        if (nationalId is not null && await db.FamilyMembers.AnyAsync(m => m.NationalId == nationalId, ct))
        {
            return Result.Failure<Guid>(BeneficiaryErrors.NationalIdTaken);
        }

        string number = await DocumentNumbering.NextAsync(db, "ben_number_seq", "BEN", 4, ct);
        var beneficiary = Beneficiary.Create(
            number, command.FullNameAr, command.Phone, command.SocialStatusId, command.PriorityId, command.HouseholdSize,
            command.Address, command.Notes, today, null, null, null);
        db.Beneficiaries.Add(beneficiary);

        string memberNumber = await DocumentNumbering.NextAsync(db, "ben_fam_number_seq", FamilyMember.NumberPrefix, FamilyMember.NumberWidth, ct);
        Gender? gender = EgyptianNationalId.TryParse(nationalId, today, out NationalIdInfo parsed) ? parsed.Gender : null;
        db.FamilyMembers.Add(FamilyMember.Create(
            beneficiary.Id, memberNumber, command.FullNameAr, FamilyRelation.Head, null, true, gender, nationalId,
            command.DateOfBirth, command.Phone, false, null, today));

        await BeneficiaryClassification.SetCaseTypesAsync(db, beneficiary.Id, command.CaseTypeIds, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success(beneficiary.Id);
    }
}
