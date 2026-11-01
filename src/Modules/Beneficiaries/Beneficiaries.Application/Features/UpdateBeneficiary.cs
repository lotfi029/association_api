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
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.SocialStatusId).NotEmpty();
        BeneficiaryClassification.CaseTypeRules(this, c => c.CaseTypeIds);
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
        FamilyIncome.Rules(this, c => c.MonthlyIncome, c => c.IncomeSources);
    }
}

internal sealed class UpdateBeneficiaryHandler(BeneficiariesDbContext db) : ICommandHandler<UpdateBeneficiaryCommand>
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

        Result income = await FamilyIncome.CheckAsync(db, command.IncomeStatusId, beneficiary.IncomeStatusId, ct);
        if (income.IsFailure)
        {
            return income;
        }

        // FAM-A2 (plan §4.1): the family-level fields only; the members (identity included) have their own endpoints.
        beneficiary.Update(
            command.FullNameAr, command.Phone, command.SocialStatusId, command.PriorityId, command.DeclaredHouseholdSize, command.Address,
            command.Notes, command.IncomeStatusId, command.MonthlyIncome, command.IncomeSources);
        await BeneficiaryClassification.SetCaseTypesAsync(db, beneficiary.Id, command.CaseTypeIds, ct);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
