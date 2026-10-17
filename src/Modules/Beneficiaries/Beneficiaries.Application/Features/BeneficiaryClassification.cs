using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

/// <summary>
/// BS-A2: the one place a beneficiary's case types (change #8, many) and priority (change #7) are checked and written.
/// <list type="bullet">
/// <item>Case types: 1..10, distinct (the validators, <see cref="CaseTypeRules"/>); every id exists (400
/// <c>Beneficiary.CaseTypeNotFound</c>); a case type the beneficiary does not already hold must be active (409
/// <c>CaseType.Inactive</c>) - one it already holds may stay after being deactivated (the RV6 HR-M6 rule).</item>
/// <item>Priority: optional; exists (400 <c>Beneficiary.PriorityNotFound</c>); a new one must be active (409
/// <c>Priority.Inactive</c>), an unchanged one may stay inactive.</item>
/// </list>
/// The link rows are replaced as a set (removed ones deleted, new ones added) - assignment rows, audited.
/// </summary>
internal static class BeneficiaryClassification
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
            return Result.Failure(BeneficiaryErrors.CaseTypeNotFound);
        }

        List<Guid> held = beneficiaryId is Guid id
            ? await db.BeneficiaryCaseTypes.Where(l => l.BeneficiaryId == id).Select(l => l.CaseTypeId).ToListAsync(ct)
            : [];
        if (found.Any(c => !c.IsActive && !held.Contains(c.Id)))
        {
            return Result.Failure(BeneficiaryErrors.CaseTypeInactive);
        }

        if (priorityId is Guid p)
        {
            bool? active = await db.BeneficiaryPriorities.Where(x => x.Id == p).Select(x => (bool?)x.IsActive).FirstOrDefaultAsync(ct);
            if (active is null)
            {
                return Result.Failure(BeneficiaryErrors.PriorityNotFound);
            }

            if (active == false && p != currentPriorityId)
            {
                return Result.Failure(BeneficiaryErrors.PriorityInactive);
            }
        }

        return Result.Success();
    }

    /// <summary>Makes the beneficiary's link rows exactly <paramref name="caseTypeIds"/>.</summary>
    public static async Task SetCaseTypesAsync(BeneficiariesDbContext db, Guid beneficiaryId, IReadOnlyList<Guid> caseTypeIds, CancellationToken ct)
    {
        List<BeneficiaryCaseType> current = await db.BeneficiaryCaseTypes.Where(l => l.BeneficiaryId == beneficiaryId).ToListAsync(ct);
        db.BeneficiaryCaseTypes.RemoveRange(current.Where(l => !caseTypeIds.Contains(l.CaseTypeId)));
        foreach (Guid caseTypeId in caseTypeIds.Where(c => current.All(l => l.CaseTypeId != c)))
        {
            db.BeneficiaryCaseTypes.Add(BeneficiaryCaseType.Create(beneficiaryId, caseTypeId));
        }
    }
}
