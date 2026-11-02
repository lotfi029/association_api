using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>
/// BS-A2: the one place a beneficiary's case types (change #8, many) and priority (change #7) are checked and written.
/// <list type="bullet">
/// <item>Case types: 1..10, distinct (the validators, <see cref="CaseTypeRules"/>); every id exists (400
/// <c>Family.CaseTypeNotFound</c>); a case type the beneficiary does not already hold must be active (409
/// <c>CaseType.Inactive</c>) - one it already holds may stay after being deactivated (the RV6 HR-M6 rule).</item>
/// <item>Priority: optional; exists (400 <c>Family.PriorityNotFound</c>); a new one must be active (409
/// <c>Priority.Inactive</c>), an unchanged one may stay inactive.</item>
/// </list>
/// The link rows are replaced as a set (removed ones deleted, new ones added) - assignment rows, audited.
/// </summary>
internal static class FamilyClassification
{
    public const int MaxCaseTypes = 10;

    public static void CaseTypeRules<T>(AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, IReadOnlyList<Guid>>> caseTypeIds)
    {
        v.RuleFor(caseTypeIds).NotNull().WithMessage("اختر نوع حالة واحدًا على الأقل.");
        v.RuleFor(caseTypeIds).Must(ids => ids is null || ids.Count is >= 1 and <= MaxCaseTypes)
            .WithMessage($"عدد أنواع الحالة من 1 إلى {MaxCaseTypes}.");
        v.RuleFor(caseTypeIds).Must(ids => ids is null || ids.Distinct().Count() == ids.Count).WithMessage("أنواع الحالة مكررة.");
        v.RuleFor(caseTypeIds).Must(ids => ids is null || ids.All(id => id != Guid.Empty)).WithMessage("نوع الحالة غير صالح.");
    }

    public static async Task<Result> CheckAsync(
        BeneficiariesDbContext db, IReadOnlyList<Guid> caseTypeIds, Guid? priorityId, Guid? beneficiaryId, Guid? currentPriorityId, CancellationToken ct)
    {
        var found = await db.CaseTypes.Where(c => caseTypeIds.Contains(c.Id)).Select(c => new { c.Id, c.IsActive }).ToListAsync(ct);
        if (found.Count != caseTypeIds.Count)
        {
            return Result.Failure(FamilyErrors.CaseTypeNotFound);
        }

        List<Guid> held = beneficiaryId is Guid id
            ? await db.FamilyCaseTypes.Where(l => l.FamilyId == id).Select(l => l.CaseTypeId).ToListAsync(ct)
            : [];
        if (found.Any(c => !c.IsActive && !held.Contains(c.Id)))
        {
            return Result.Failure(FamilyErrors.CaseTypeInactive);
        }

        if (priorityId is Guid p)
        {
            bool? active = await db.BeneficiaryPriorities.Where(x => x.Id == p).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(FamilyErrors.PriorityNotFound);
            }

            if (active == false && p != currentPriorityId)
            {
                return Result.Failure(FamilyErrors.PriorityInactive);
            }
        }

        return Result.Success();
    }

    /// <summary>Makes the beneficiary's link rows exactly <paramref name="caseTypeIds"/>.</summary>
    public static async Task<Result> SetCaseTypesAsync(BeneficiariesDbContext db, Guid beneficiaryId, IReadOnlyList<Guid> caseTypeIds, CancellationToken ct)
    {
        List<FamilyCaseType> current = await db.FamilyCaseTypes.Where(l => l.FamilyId == beneficiaryId).ToListAsync(ct);
        db.FamilyCaseTypes.RemoveRange(current.Where(l => !caseTypeIds.Contains(l.CaseTypeId)));
        foreach (Guid caseTypeId in caseTypeIds.Where(c => current.All(l => l.CaseTypeId != c)))
        {
            Result<FamilyCaseType> familyCaseType1 = FamilyCaseType.Create(beneficiaryId, caseTypeId).AddTo(db.FamilyCaseTypes);
            if (familyCaseType1.IsFailure)
            {
                return familyCaseType1.Error;
            }
        }

        return Result.Success();
    }
}
