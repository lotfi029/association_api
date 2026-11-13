using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class UpdateFamilyValidator : AbstractValidator<UpdateFamilyCommand>
{
    public UpdateFamilyValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم المستفيد مطلوب.").MaximumLength(150);
        RuleFor(c => c.Phone).MaximumLength(30);
        FamilyClassification.CaseTypeRules(this, c => c.CaseTypeIds);
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.DeclaredHouseholdSize).InclusiveBetween(1, 50).When(c => c.DeclaredHouseholdSize is not null).WithMessage("عدد الأفراد المُعلن من 1 إلى 50."); // FC-FIX-1 (M1)
        RuleFor(c => c.Notes).MaximumLength(1000);
        FamilyIncomeRules.Rules(this, c => c.MonthlyIncome, c => c.IncomeSources);
    }
}

internal sealed class UpdateFamilyHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateFamilyCommand>
{
    public async Task<Result> HandleAsync(UpdateFamilyCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.Id)], ct); // RVF: the family key first - every writer takes it before the row
        Family? beneficiary = await db.Families.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (beneficiary is null)
        {
            return Result.Failure(FamilyErrors.NotFound);
        }

        // FC A1 (F3): the alias PUT's family socialStatusId belongs to the head now (S1) - applied there.
        Beneficiary? head = null;
        if (command.LegacyHeadSocialStatusId is Guid legacySocial)
        {
            if (!await db.SocialStatuses.AnyAsync(s => s.Id == legacySocial, ct))
            {
                return Result.Failure(FamilyErrors.SocialStatusNotFound);
            }

            head = await db.Beneficiaries.FirstOrDefaultAsync(m => m.FamilyId == beneficiary.Id && m.IsHead && m.Status == BeneficiaryStatus.Active, ct);
        }

        Result classification = await FamilyClassification.CheckAsync(
            db, command.CaseTypeIds, command.PriorityId, beneficiary.Id, beneficiary.PriorityId, ct);
        if (classification.IsFailure)
        {
            return classification;
        }

        Result income = await FamilyIncomeRules.CheckAsync(db, command.IncomeStatusId, beneficiary.IncomeStatusId, ct);
        if (income.IsFailure)
        {
            return income;
        }

        // FC A2: the address chain and the case flags - kept as stored by the FAM alias PUT (its body has neither).
        if (!command.KeepCaseData)
        {
            Result address = await FamilyAddress.CheckAsync(db, command.GovernorateId, command.CenterId, command.VillageId, beneficiary, ct);
            if (address.IsFailure)
            {
                return address;
            }

            beneficiary.SetAddress(command.GovernorateId, command.CenterId, command.VillageId);
            beneficiary.SetCaseFlags(command.BenefitsFromFoodBank, command.HasRationCard);
        }

        // FAM-A2 (plan §4.1): the family-level fields only; the members (identity included) have their own endpoints.
        Result updated = beneficiary.Update(
            command.NameAr, command.Phone, command.PriorityId, command.DeclaredHouseholdSize, command.Address,
            command.Notes, command.IncomeStatusId, command.MonthlyIncome, command.IncomeSources);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        head?.SetSocialStatus(command.LegacyHeadSocialStatusId);
        Result caseTypes = await FamilyClassification.SetCaseTypesAsync(db, beneficiary.Id, command.CaseTypeIds, ct);
        if (caseTypes.IsFailure)
        {
            return caseTypes.Error;
        }


        await db.SaveChangesAsync(ct);
        // FC-FIX-2 (R-H3, D4): MonthlyIncome = TotalIncome once the family has income lines - a typed value never wins.
        await FamilyTotalsService.RecomputeAsync(db, beneficiary.Id, ct);
        return Result.Success();
    }
}
