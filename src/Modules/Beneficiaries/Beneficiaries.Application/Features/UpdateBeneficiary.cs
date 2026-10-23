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

internal sealed class UpdateBeneficiaryValidator : AbstractValidator<UpdateBeneficiaryCommand>
{
    public UpdateBeneficiaryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.FullNameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NationalId).MaximumLength(30);
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.SocialStatusId).NotEmpty();
        BeneficiaryClassification.CaseTypeRules(this, c => c.CaseTypeIds);
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateBeneficiaryHandler(BeneficiariesDbContext db, TimeProvider timeProvider) : ICommandHandler<UpdateBeneficiaryCommand>
{
    public async Task<Result> HandleAsync(UpdateBeneficiaryCommand command, CancellationToken ct = default)
    {
        Beneficiary? beneficiary = await db.Beneficiaries.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (beneficiary is null)
        {
            return Result.Failure(BeneficiaryErrors.NotFound);
        }

        if (!await db.SocialStatuses.AnyAsync(s => s.Id == command.SocialStatusId, ct))
        {
            return Result.Failure(BeneficiaryErrors.SocialStatusNotFound);
        }

        Result classification = await BeneficiaryClassification.CheckAsync(
            db, command.CaseTypeIds, command.PriorityId, beneficiary.Id, beneficiary.PriorityId, ct);
        if (classification.IsFailure)
        {
            return classification;
        }

        // FAM-A1: the identity is the active head member's (the A2 contract moves it to the member endpoints).
        FamilyMember? head = await db.FamilyMembers.FirstOrDefaultAsync(m => m.FamilyId == beneficiary.Id && m.IsHead && m.Status == MemberStatus.Active, ct);
        string? nationalId = EgyptianNationalId.Normalize(command.NationalId);
        if (nationalId is not null && await db.FamilyMembers.AnyAsync(m => m.NationalId == nationalId && (head == null || m.Id != head.Id), ct))
        {
            return Result.Failure(BeneficiaryErrors.NationalIdTaken);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        beneficiary.Update(
            command.FullNameAr, command.Phone, command.SocialStatusId, command.PriorityId, command.HouseholdSize, command.Address,
            command.Notes, beneficiary.IncomeStatusId, beneficiary.MonthlyIncome, beneficiary.IncomeSources);
        head?.UpdateDetails(
            head.FullNameAr, head.Relation, head.RelationOther, head.Gender, nationalId, command.DateOfBirth, head.Phone, head.IsOrphan,
            head.EducationStatusId, head.EducationDetail, head.WorkStatusId, head.Occupation, head.Notes, today);
        await BeneficiaryClassification.SetCaseTypesAsync(db, beneficiary.Id, command.CaseTypeIds, ct);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
