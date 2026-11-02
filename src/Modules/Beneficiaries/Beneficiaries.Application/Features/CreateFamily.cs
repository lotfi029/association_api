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

internal sealed class CreateFamilyValidator : AbstractValidator<CreateFamilyCommand>
{
    public CreateFamilyValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الأسرة مطلوب.").MaximumLength(150);
        RuleFor(c => c.Phone).MaximumLength(30);
        FamilyClassification.CaseTypeRules(this, c => c.CaseTypeIds);
        RuleFor(c => c.Address).MaximumLength(300);
        RuleFor(c => c.DeclaredHouseholdSize).InclusiveBetween(1, 50).When(c => c.DeclaredHouseholdSize is not null).WithMessage("عدد الأفراد المُعلن من 1 إلى 50."); // FC-FIX-1 (M1)
        RuleFor(c => c.Notes).MaximumLength(1000);
        FamilyIncomeRules.Rules(this, c => c.MonthlyIncome, c => c.IncomeSources);
        BeneficiaryInputs.Rules(this, c => c.Head, genderRequired: true);
        RuleFor(c => c.Members).Must(m => m is null || m.Count <= BeneficiaryInputs.MaxMembersPerRequest)
            .WithMessage($"عدد الأفراد في الطلب الواحد حتى {BeneficiaryInputs.MaxMembersPerRequest}.");
        RuleForEach(c => c.Members).SetValidator(new NewBeneficiaryInputValidator());
    }
}

/// <summary>Inventory.Families.Create. FAM-A2 (plan §4.1): the family is created WITH its head (required) and the
/// optional other members, in one transaction; the <c>BEN_</c> number (FR-BEN-001, never typed) and the members'
/// <c>BEN_FAM_</c> numbers are assigned together. Every national id is checked across every member of every family
/// (plan §3.1) and must not repeat inside the request; the head is «رب الأسرة» whatever relation is sent, and no other
/// member may be sent as a second head.</summary>
/// <remarks>FC A1 (ERD rule 1): the head and every person go through <see cref="BeneficiaryWriter.ResolveIdentity"/> (ID
/// type + a required, valid number; date of birth and gender derived from an Egyptian national id) BEFORE anything is
/// written; any person's error fails the whole request, so the family is never created without its head.</remarks>
internal sealed class CreateFamilyHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateFamilyCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateFamilyCommand command, CancellationToken ct = default)
    {
        Result check = await FamilyClassification.CheckAsync(db, command.CaseTypeIds, command.PriorityId, null, null, ct);
        if (check.IsSuccess)
        {
            check = await FamilyIncomeRules.CheckAsync(db, command.IncomeStatusId, null, ct);
        }

        // FC A2 (D6): the governorate is required on the canonical create; the address chain is checked either way.
        if (check.IsSuccess && command.RequireGovernorate && command.GovernorateId is null)
        {
            check = Result.Failure(CaseDataErrors.GovernorateRequired);
        }

        if (check.IsSuccess)
        {
            check = await FamilyAddress.CheckAsync(db, command.GovernorateId, command.CenterId, command.VillageId, null, ct);
        }

        IReadOnlyList<BeneficiaryInput> others = command.Members ?? [];
        if (check.IsSuccess && others.Any(m => BeneficiaryInputs.TryRelation(m.Relation, out FamilyRelation r) && r == FamilyRelation.Head))
        {
            check = Result.Failure(BeneficiaryErrors.RelationHeadNotAllowed);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        BeneficiaryInput[] people = [command.Head, .. others];
        var identities = new ResolvedIdentity[people.Length];
        for (int i = 0; i < people.Length && check.IsSuccess; i++)
        {
            Result<ResolvedIdentity> resolved = BeneficiaryWriter.ResolveIdentity(people[i], today);
            check = resolved.IsSuccess ? Result.Success() : Result.Failure(resolved.Error);
            if (resolved.IsSuccess)
            {
                identities[i] = resolved.Value;
            }
        }

        List<string> ids = check.IsFailure ? [] : [.. identities.Select(x => x.Number)];
        if (check.IsSuccess && ids.Distinct().Count() != ids.Count)
        {
            check = Result.Failure(BeneficiaryErrors.NationalIdRepeated);
        }

        // FAM-A5 (F5): every member's national-id lock at once, sorted (AcquireXactAsync orders the keys), BEFORE any check -
        // two creates sharing two ids in opposite request order would otherwise deadlock. The per-member check below
        // re-takes its own key, already held (a no-op wait).
        if (check.IsSuccess && ids.Count > 0)
        {
            await AdvisoryLock.AcquireXactAsync(db, ids.Select(NationalIdLock.KeyFor), ct);
        }

        bool health = currentUser.HasPermission(BeneficiariesPermissions.Members.Health);
        for (int i = 0; i < people.Length && check.IsSuccess; i++)
        {
            check = await BeneficiaryWriter.CheckIdNumberAsync(db, identities[i], null, ct);
            if (check.IsSuccess)
            {
                check = await BeneficiaryWriter.CheckLookupsAsync(db, people[i], null, health, ct);
            }
        }

        if (check.IsFailure)
        {
            return Result.Failure<Guid>(check.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "ben_number_seq", "BEN", 4, ct);
        Result<Family> familyResult = Family.Create(
            number, command.NameAr, command.Phone, command.PriorityId, command.DeclaredHouseholdSize,
            command.Address, command.Notes, today, command.IncomeStatusId, command.MonthlyIncome, command.IncomeSources);
        if (familyResult.IsFailure)
        {
            return familyResult.Error;
        }

        Family family = familyResult.Value!;
        family.SetAddress(command.GovernorateId, command.CenterId, command.VillageId);
        family.SetCaseFlags(command.BenefitsFromFoodBank, command.HasRationCard);
        db.Families.Add(family);

        for (int i = 0; i < people.Length; i++)
        {
            Result<Beneficiary> added = await BeneficiaryWriter.AddAsync(db, family.Id, people[i], identities[i], isHead: i == 0, health, today, ct);
            if (added.IsFailure)
            {
                return added.Error;
            }
        }

        Result caseTypes = await FamilyClassification.SetCaseTypesAsync(db, family.Id, command.CaseTypeIds, ct);
        if (caseTypes.IsFailure)
        {
            return caseTypes.Error;
        }

        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, family.Id, ct);
        return Result.Success(family.Id);
    }
}

/// <summary>FAM-A2 (O2): the family's income - per family. The status exists (400) and a newly given one is active (409);
/// the amount is ≥ 0 with at most 2 decimals.</summary>
internal static class FamilyIncomeRules
{
    public static void Rules<T>(
        AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, decimal?>> monthlyIncome,
        System.Linq.Expressions.Expression<Func<T, string?>> incomeSources)
    {
        v.RuleFor(monthlyIncome).GreaterThanOrEqualTo(0).WithMessage("الدخل الشهري لا يكون سالبًا.")
            .PrecisionScale(12, 2, true).WithMessage("الدخل الشهري: رقم بخانتين عشريتين على الأكثر.");
        v.RuleFor(incomeSources).MaximumLength(Family.IncomeSourcesMax);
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
