using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>NWF (04 create: "runs the root rules"): the rules the needs tree's root puts on a need - kept from the line era
/// (H2/H4, N5, FC-FIX-2). The category is a selectable, active node; its root decides the target (family / person), the
/// minimum age and the social statuses; a sensitive root answers like an unknown one without Members.Health (ERD rule 13).</summary>
internal sealed class NeedRootRules(BeneficiariesDbContext db)
{
    /// <summary><paramref name="currentCategoryId"/>: the need's own category on an edit - an inactive one it already has
    /// may stay.</summary>
    public async Task<Result<NeedCategory>> CheckAsync(
        Guid familyId, Guid? beneficiaryId, Guid categoryId, Guid? currentCategoryId, bool health, DateOnly today, CancellationToken ct)
    {
        NeedTreeIndex tree = await NeedTreeIndex.LoadAsync(db, ct);
        if (!tree.ById.TryGetValue(categoryId, out NeedCategory? category))
        {
            return CaseDataErrors.NeedCategoryNotSelectable;
        }

        NeedCategory root = tree.Root(category);
        if (root.IsSensitive && !health)
        {
            // FC-FIX-2 (R-M6): never say that the category is medical.
            return CaseDataErrors.NeedRootRequired;
        }

        bool kept = categoryId == currentCategoryId;
        if (!category.IsSelectable)
        {
            return CaseDataErrors.NeedCategoryNotSelectable;
        }

        if (!kept && (!root.IsActive || !category.IsActive))
        {
            return CaseDataErrors.NeedCategoryInactive;
        }

        Result target = await CheckTargetAsync(root, familyId, beneficiaryId, today, ct);
        return target.IsFailure ? target.Error : root;
    }

    private async Task<Result> CheckTargetAsync(NeedCategory root, Guid familyId, Guid? beneficiaryId, DateOnly today, CancellationToken ct)
    {
        if (root.Target == NeedTarget.Family && beneficiaryId is not null)
        {
            return CaseDataErrors.NeedTargetFamilyOnly;
        }

        if (root.Target == NeedTarget.Beneficiary && beneficiaryId is null)
        {
            return CaseDataErrors.NeedTargetBeneficiaryOnly;
        }

        if (beneficiaryId is not Guid personId)
        {
            return Result.Success();
        }

        var person = await db.Beneficiaries.AsNoTracking()
            .Where(b => b.Id == personId && b.FamilyId == familyId && b.Status == BeneficiaryStatus.Active)
            .Select(b => new { b.DateOfBirth, b.SocialStatusId }).FirstOrDefaultAsync(ct);
        if (person is null)
        {
            return CaseDataErrors.NeedBeneficiaryNotInFamily;
        }

        if (root.MinAge is short min && (IdentityRules.AgeYears(person.DateOfBirth, today) ?? -1) < min)
        {
            return CaseDataErrors.NeedMinAge;
        }

        IReadOnlyList<Guid> allowed = NeedTreeIndex.StatusIds(root);
        return allowed.Count > 0 && (person.SocialStatusId is not Guid s || !allowed.Contains(s))
            ? CaseDataErrors.NeedSocialStatus
            : Result.Success();
    }
}
