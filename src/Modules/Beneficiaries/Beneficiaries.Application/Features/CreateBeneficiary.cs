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

internal sealed class CreateBeneficiaryValidator : AbstractValidator<CreateBeneficiaryCommand>
{
    public CreateBeneficiaryValidator()
    {
        RuleFor(c => c.FullNameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.Phone).MaximumLength(30);
        RuleFor(c => c.SocialStatusId).NotEmpty();
        BeneficiaryClassification.CaseTypeRules(this, c => c.CaseTypeIds);
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.Notes).MaximumLength(500);
        FamilyIncome.Rules(this, c => c.MonthlyIncome, c => c.IncomeSources);
        FamilyMemberInputs.Rules(this, c => c.Head, genderRequired: true);
        RuleFor(c => c.Members).Must(m => m is null || m.Count <= FamilyMemberInputs.MaxMembersPerRequest)
            .WithMessage($"عدد الأفراد في الطلب الواحد حتى {FamilyMemberInputs.MaxMembersPerRequest}.");
        RuleForEach(c => c.Members).SetValidator(new NewFamilyMemberInputValidator());
    }
}

/// <summary>Inventory.Beneficiaries.Create. FAM-A2 (plan §4.1): the family is created WITH its head (required) and the
/// optional other members, in one transaction; the <c>BEN_</c> number (FR-BEN-001, never typed) and the members'
/// <c>BEN_FAM_</c> numbers are assigned together. Every national id is checked across every member of every family
/// (plan §3.1) and must not repeat inside the request; the head is «رب الأسرة» whatever relation is sent, and no other
/// member may be sent as a second head.</summary>
internal sealed class CreateBeneficiaryHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateBeneficiaryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateBeneficiaryCommand command, CancellationToken ct = default)
    {
        if (!await db.SocialStatuses.AnyAsync(s => s.Id == command.SocialStatusId, ct))
        {
            return Result.Failure<Guid>(BeneficiaryErrors.SocialStatusNotFound);
        }

        Result check = await BeneficiaryClassification.CheckAsync(db, command.CaseTypeIds, command.PriorityId, null, null, ct);
        if (check.IsSuccess)
        {
            check = await FamilyIncome.CheckAsync(db, command.IncomeStatusId, null, ct);
        }

        IReadOnlyList<FamilyMemberInput> others = command.Members ?? [];
        if (check.IsSuccess && others.Any(m => FamilyMemberInputs.TryRelation(m.Relation, out FamilyRelation r) && r == FamilyRelation.Head))
        {
            check = Result.Failure(FamilyMemberErrors.RelationHeadNotAllowed);
        }

        List<string> ids = [.. new[] { command.Head }.Concat(others).Select(m => EgyptianNationalId.Normalize(m.NationalId)).OfType<string>()];
        if (check.IsSuccess && ids.Distinct().Count() != ids.Count)
        {
            check = Result.Failure(FamilyMemberErrors.NationalIdRepeated);
        }

        // FAM-A5 (F5): every member's national-id lock at once, sorted (AcquireXactAsync orders the keys), BEFORE any check -
        // two creates sharing two ids in opposite request order would otherwise deadlock. The per-member check below
        // re-takes its own key, already held (a no-op wait).
        if (check.IsSuccess && ids.Count > 0)
        {
            await AdvisoryLock.AcquireXactAsync(db, ids.Select(NationalIdLock.KeyFor), ct);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        foreach (FamilyMemberInput member in new[] { command.Head }.Concat(others))
        {
            if (check.IsFailure)
            {
                break;
            }

            check = await FamilyMemberWriter.CheckNationalIdAsync(db, EgyptianNationalId.Normalize(member.NationalId), null, ct);
            if (check.IsSuccess)
            {
                check = await FamilyMemberWriter.CheckLookupsAsync(db, member, null, health, ct);
            }
        }

        if (check.IsFailure)
        {
            return Result.Failure<Guid>(check.Error);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        string number = await DocumentNumbering.NextAsync(db, "ben_number_seq", "BEN", 4, ct);
        var family = Beneficiary.Create(
            number, command.FullNameAr, command.Phone, command.SocialStatusId, command.PriorityId, command.DeclaredHouseholdSize,
            command.Address, command.Notes, today, command.IncomeStatusId, command.MonthlyIncome, command.IncomeSources);
        db.Beneficiaries.Add(family);

        await FamilyMemberWriter.AddAsync(db, family.Id, command.Head, isHead: true, health, today, ct);
        foreach (FamilyMemberInput member in others)
        {
            await FamilyMemberWriter.AddAsync(db, family.Id, member, isHead: false, health, today, ct);
        }

        await BeneficiaryClassification.SetCaseTypesAsync(db, family.Id, command.CaseTypeIds, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success(family.Id);
    }
}

/// <summary>FAM-A2 (O2): the family's income - per family. The status exists (400) and a newly given one is active (409);
/// the amount is ≥ 0 with at most 2 decimals.</summary>
internal static class FamilyIncome
{
    public static void Rules<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, decimal?>> monthlyIncome,
        System.Linq.Expressions.Expression<Func<T, string?>> incomeSources)
    {
        v.RuleFor(monthlyIncome).GreaterThanOrEqualTo(0).WithMessage("الدخل الشهري لا يكون سالبًا.")
            .PrecisionScale(12, 2, true).WithMessage("الدخل الشهري: رقم بخانتين عشريتين على الأكثر.");
        v.RuleFor(incomeSources).MaximumLength(Beneficiary.IncomeSourcesMax);
    }

    public static async Task<Result> CheckAsync(BeneficiariesDbContext db, Guid? incomeStatusId, Guid? current, CancellationToken ct)
    {
        if (incomeStatusId is not Guid id)
        {
            return Result.Success();
        }

        bool? active = await db.IncomeStatuses.Where(x => x.Id == id).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
        return active is null ? Result.Failure(FamilyErrors.IncomeStatusNotFound)
            : active == false && id != current ? Result.Failure(FamilyErrors.IncomeStatusInactive)
            : Result.Success();
    }
}
