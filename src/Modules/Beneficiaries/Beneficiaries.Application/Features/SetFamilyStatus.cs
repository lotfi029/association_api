using Beneficiaries.Application.Features.Spn;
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

internal sealed class SetFamilyActiveValidator : AbstractValidator<SetFamilyActiveCommand>
{
    public SetFamilyActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Families.ChangeStatus. FAM-A1 (FAM-A0 R8): the INV-FIX-4/M9 national-id check on reactivation and
/// its 23505 mapping are gone - national ids live on the family members, unique across every status, so reactivating a
/// family can no longer clash on one. FAM-A2: reactivating needs an active head (409 <c>Family.NoActiveHead</c>).</summary>
internal sealed class SetFamilyActiveHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider) : ICommandHandler<SetFamilyActiveCommand>
{
    public async Task<Result> HandleAsync(SetFamilyActiveCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.Id)], ct); // RVF: the family key first - every writer takes it before the row
        Family? beneficiary = await db.Families.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (beneficiary is null)
        {
            return Result.Failure(FamilyErrors.NotFound);
        }

        if (command.IsActive)
        {
            // FAM-A4 (plan §4.5): a merged family stays inactive - its members live in the family it was merged into.
            if (beneficiary.MergedIntoId is not null)
            {
                return Result.Failure(FamilyErrors.MergedCannotActivate);
            }

            // FAM-A2 (plan §3 rule 2): a family can't become active without an active head.
            if (!await db.Beneficiaries.AnyAsync(m => m.FamilyId == beneficiary.Id && m.IsHead && m.Status == BeneficiaryStatus.Active, ct))
            {
                return Result.Failure(FamilyErrors.NoActiveHead);
            }

            beneficiary.ChangeStatus(FamilyStatus.Active, OrganizationCalendar.Today(timeProvider), null);
        }
        else
        {
            DateOnly today = OrganizationCalendar.Today(timeProvider);
            Result ended = await SpnLifecycle.EndFamilyAsync(
                db, beneficiary.Id, today, "أصبحت الأسرة غير نشطة", SpnRules.Employee(currentUser), timeProvider, ct);
            if (ended.IsFailure)
            {
                return ended;
            }

            beneficiary.ChangeStatus(FamilyStatus.Inactive, today, "إيقاف التفعيل");
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ChangeFamilyStatusValidator : AbstractValidator<ChangeFamilyStatusCommand>
{
    public ChangeFamilyStatusValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).MaximumLength(Family.StatusReasonMax);
    }
}

/// <summary>Inventory.Beneficiaries.ChangeStatus (FC A1, ERD rule 12): Active · Waiting · Suspended · Inactive, with a reason
/// (3..300) for every state but Active. Going back to Active (from anything) follows the FAM rules: never a merged family,
/// and only with an active head. Waiting never blocks aid (W2); Suspended warns in the pickers; Inactive refuses new links
/// (the generated <c>IsActive</c> every link guard reads).</summary>
internal sealed class ChangeFamilyStatusHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider) : ICommandHandler<ChangeFamilyStatusCommand>
{
    public async Task<Result> HandleAsync(ChangeFamilyStatusCommand command, CancellationToken ct = default)
    {
        if (!EnumInput.TryParseDefined(command.Status, out FamilyStatus status))
        {
            return Result.Failure(FamilyErrors.StatusInvalid);
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.Id)], ct); // RVF: the family key first - every writer takes it before the row

        Family? family = await db.Families.FirstOrDefaultAsync(b => b.Id == command.Id, ct);
        if (family is null)
        {
            return Result.Failure(FamilyErrors.NotFound);
        }

        if (status != FamilyStatus.Active && ReasonRules.TooShort(command.Reason))
        {
            return Result.Failure(FamilyErrors.StatusReasonRequired);
        }

        if (status != FamilyStatus.Inactive && family.MergedIntoId is not null)
        {
            return Result.Failure(FamilyErrors.MergedCannotActivate);
        }

        if (status != FamilyStatus.Inactive
            && !await db.Beneficiaries.AnyAsync(m => m.FamilyId == family.Id && m.IsHead && m.Status == BeneficiaryStatus.Active, ct))
        {
            return Result.Failure(FamilyErrors.NoActiveHead);
        }

        if (status == FamilyStatus.Inactive && family.Status != FamilyStatus.Inactive)
        {
            Result ended = await SpnLifecycle.EndFamilyAsync(db, family.Id, OrganizationCalendar.Today(timeProvider),
                $"أصبحت الأسرة غير نشطة: {command.Reason!.Trim()}", SpnRules.Employee(currentUser), timeProvider, ct);
            if (ended.IsFailure)
            {
                return ended;
            }
        }

        family.ChangeStatus(status, OrganizationCalendar.Today(timeProvider), command.Reason?.Trim());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
