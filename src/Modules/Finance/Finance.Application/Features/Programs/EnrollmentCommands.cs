using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Application.Features.SponsorMonth;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Programs;

/// <summary>SE-1: the enrollment rules - the family (and person) link checks, eligibility and the shares.</summary>
internal static class EnrollmentRules
{
    /// <summary>The family link check (BS-A4: shared family key) and, for a person, the member check (FAM-A3).</summary>
    public static async Task<Result<FamilyRef>> FamilyAsync(
        FinanceDbContext db, IFamilyDirectory families, Guid familyId, Guid? beneficiaryId, CancellationToken ct)
    {
        FamilyLinkState state = await FamilyLinkGuard.CheckAsync(db, families, familyId, ct);
        if (state == FamilyLinkState.NotFound)
        {
            return Result.Failure<FamilyRef>(TransactionErrors.BeneficiaryNotFound);
        }

        if (state == FamilyLinkState.Inactive)
        {
            return Result.Failure<FamilyRef>(ProgramErrors.FamilyInactive);
        }

        if (beneficiaryId is Guid member
            && await BeneficiaryLinkGuard.CheckAsync(db, families, member, familyId, ct) != BeneficiaryLinkState.Ok)
        {
            return Result.Failure<FamilyRef>(ProgramErrors.MemberNotInFamily);
        }

        FamilyRef family = (await families.GetAsync([familyId], ct))[0];
        return Result.Success(family);
    }

    /// <summary>The program's conditions, strictly: one of its case types, one of its priorities, net income ≤ its maximum
    /// (an empty list or no maximum means no condition; an unknown income counts as 0).</summary>
    public static bool Eligible(SupportProgram program, FamilyRef family)
    {
        if (program.EligibleCaseTypeIds.Count > 0 && !family.CaseTypeIds.Any(program.EligibleCaseTypeIds.Contains))
        {
            return false;
        }

        if (program.EligiblePriorityIds.Count > 0
            && (family.PriorityId is not Guid priority || !program.EligiblePriorityIds.Contains(priority)))
        {
            return false;
        }

        return program.MaxMonthlyIncome is not decimal max || (family.NetIncome ?? 0m) <= max;
    }

    /// <summary>Each share names a live (not ended) commitment of this program, once; Σ ≤ 100.</summary>
    public static async Task<Result> CheckSharesAsync(
        FinanceDbContext db, IFundContext fundContext, Guid programId, IReadOnlyList<ShareInput> shares, CancellationToken ct)
    {
        if (shares.Count == 0)
        {
            return Result.Success();
        }

        if (shares.Select(s => s.ProgramSponsorId).Distinct().Count() != shares.Count)
        {
            return ProgramErrors.ShareDuplicate;
        }

        if (shares.Sum(s => s.Percent) > 100m)
        {
            return ProgramErrors.SharesOverHundred;
        }

        var ids = shares.Select(s => s.ProgramSponsorId).ToList();
        int live = await db.ProgramSponsors.ApplyFundScope(db, fundContext)
            .CountAsync(s => ids.Contains(s.Id) && s.ProgramId == programId && s.Status != CommitmentStatus.Ended, ct);
        return live == ids.Count ? Result.Success() : Result.Failure(ProgramErrors.ShareSponsorInvalid);
    }

    public static Result AddShares(FinanceDbContext db, Guid enrollmentId, IReadOnlyList<ShareInput> shares)
    {
        foreach (ShareInput input in shares)
        {
            Result<EnrollmentShare> share = EnrollmentShare.Create(enrollmentId, input.ProgramSponsorId, input.Percent).AddTo(db.EnrollmentShares);
            if (share.IsFailure)
            {
                return share.Error;
            }
        }

        return Result.Success();
    }

    /// <summary>The enrollment on this program, in the caller's funds; a linked one is changed from its sponsorship.</summary>
    public static async Task<Result<ProgramEnrollment>> LoadWritableAsync(
        FinanceDbContext db, IFundContext fundContext, Guid programId, Guid id, CancellationToken ct)
    {
        ProgramEnrollment? e = await db.ProgramEnrollments.ApplyFundScope(db, fundContext)
            .FirstOrDefaultAsync(x => x.Id == id && x.ProgramId == programId, ct);
        if (e is null)
        {
            return Result.Failure<ProgramEnrollment>(ProgramErrors.EnrollmentNotFound);
        }

        return e.SponsorshipId is not null ? Result.Failure<ProgramEnrollment>(ProgramErrors.EnrollmentLinked) : Result.Success(e);
    }
}

internal sealed class EnrollFamilyHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IFamilyDirectory families,
    ISponsorshipNeedDirectory needs) : ICommandHandler<EnrollFamilyCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(EnrollFamilyCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        Result<FamilyRef> family = await EnrollmentRules.FamilyAsync(db, families, command.FamilyId, command.BeneficiaryId, ct);
        if (family.IsFailure)
        {
            return family.Error;
        }

        if (!EnrollmentRules.Eligible(program, family.Value!))
        {
            return ProgramErrors.NotEligible;
        }

        bool enrolled = await db.ProgramEnrollments.ApplyFundScope(db, fundContext).AnyAsync(
            e => e.ProgramId == program.Id && e.FamilyId == command.FamilyId && e.BeneficiaryId == command.BeneficiaryId
                && e.Status != EnrollmentStatus.Exited, ct);
        if (enrolled)
        {
            return ProgramErrors.AlreadyEnrolled;
        }

        if (command.NeedLineId is Guid lineId)
        {
            Error? needError = await needs.CheckAsync(lineId, command.FamilyId, SponsorMonthAccess.Health(currentUser), ct) switch
            {
                SponsorshipNeedCheck.Ok => null,
                SponsorshipNeedCheck.NotSponsorable => SponsorshipErrors.NeedNotSponsorable,
                SponsorshipNeedCheck.Closed => SponsorshipErrors.NeedClosed,
                _ => SponsorshipErrors.NeedNotInFamily,
            };
            if (needError is not null)
            {
                return needError;
            }
        }

        IReadOnlyList<ShareInput> shares = command.Shares ?? [];
        Result sharesOk = await EnrollmentRules.CheckSharesAsync(db, fundContext, program.Id, shares, ct);
        if (sharesOk.IsFailure)
        {
            return sharesOk.Error;
        }

        bool waiting = command.Waiting || await ProgramRules.IsFullAsync(db, fundContext, program, ct);
        Result<ProgramEnrollment> created = ProgramEnrollment.Create(
            program.Id, command.FamilyId, command.BeneficiaryId, command.NeedLineId, waiting, ProgramRules.Today(clock), null,
            command.Notes).AddTo(db.ProgramEnrollments);
        if (created.IsFailure)
        {
            return created.Error;
        }

        Result added = EnrollmentRules.AddShares(db, created.Value!.Id, shares);
        if (added.IsFailure)
        {
            return added.Error;
        }

        ProgramRules.Record(db, program.Id, waiting ? ProgramEventKind.Waitlisted : ProgramEventKind.Enrolled, created.Value!.Id,
            family.Value!.Number, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class EnrollFamilyValidator : AbstractValidator<EnrollFamilyCommand>
{
    public EnrollFamilyValidator()
    {
        RuleFor(c => c.FamilyId).NotEmpty().WithMessage("اختر المستفيد.");
        RuleFor(c => c.Notes).MaximumLength(SupportProgram.TextMax);
        RuleFor(c => c.Shares).Must(s => s is null || s.Count <= 20).WithMessage("عدد الحصص كبير.");
        RuleForEach(c => c.Shares).ChildRules(s =>
        {
            s.RuleFor(x => x.ProgramSponsorId).NotEmpty();
            s.RuleFor(x => x.Percent).InclusiveBetween(0.01m, 100m).WithMessage("نسبة الحصة بين 0.01 و100.");
        });
    }
}

/// <summary>Activate (from the waiting list - allowed past the target: someone chose this family), pause, resume.</summary>
internal sealed class EnrollmentActionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, IFamilyDirectory families)
    : ICommandHandler<EnrollmentActionCommand>
{
    public async Task<Result> HandleAsync(EnrollmentActionCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        Result<ProgramEnrollment> found = await EnrollmentRules.LoadWritableAsync(db, fundContext, command.ProgramId, command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ProgramEnrollment e = found.Value!;
        if (command.Action is "activate" or "resume")
        {
            Result<FamilyRef> family = await EnrollmentRules.FamilyAsync(db, families, e.FamilyId, e.BeneficiaryId, ct);
            if (family.IsFailure)
            {
                return family.Error;
            }
        }

        if (command.Action == "activate" && await ProgramRules.IsFullAsync(db, fundContext, loaded.Value!, ct))
        {
            return ProgramErrors.TargetReached;
        }

        (Result result, ProgramEventKind kind) = command.Action switch
        {
            "activate" => (e.Activate(ProgramRules.Today(clock)), ProgramEventKind.EnrollmentActivated),
            "pause" => (e.Pause(), ProgramEventKind.EnrollmentPaused),
            _ => (e.Resume(), ProgramEventKind.EnrollmentResumed),
        };
        if (result.IsFailure)
        {
            return result;
        }

        ProgramRules.Record(db, command.ProgramId, kind, e.Id, null, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class EnrollmentActionValidator : AbstractValidator<EnrollmentActionCommand>
{
    public EnrollmentActionValidator() =>
        RuleFor(c => c.Action).Must(a => a is "activate" or "pause" or "resume").WithMessage("الإجراء غير صحيح.");
}

/// <summary>Exit (owner answer 2). Every live share is retired. <c>ReduceSponsor</c> also lowers what each Fixed sponsor of
/// this enrollment owes by its part: monthly × percent ÷ 100 ÷ the live enrollments that sponsor shares (this one
/// included). A PerBeneficiary sponsor needs nothing - his required amount follows his live shares. A sponsor linked to a
/// monthly sponsorship is left as it is (the sponsorship decides). <c>ToPool</c>: the earmarked balance goes to the pool.</summary>
internal sealed class ExitEnrollmentHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ExitEnrollmentCommand>
{
    public async Task<Result> HandleAsync(ExitEnrollmentCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        if (!EnumInput.TryParseDefined(command.Settlement, out ExitSettlement settlement))
        {
            return DomainErrors.ValueInvalid;
        }

        Result<ProgramEnrollment> found = await EnrollmentRules.LoadWritableAsync(db, fundContext, command.ProgramId, command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ProgramEnrollment e = found.Value!;
        List<EnrollmentShare> shares = await db.EnrollmentShares.Where(s => s.EnrollmentId == e.Id && s.IsActive).ToListAsync(ct);
        if (settlement == ExitSettlement.ReduceSponsor && shares.Count > 0)
        {
            var sponsorIds = shares.Select(s => s.ProgramSponsorId).ToList();
            List<ProgramSponsor> sponsors = await db.ProgramSponsors.ApplyFundScope(db, fundContext)
                .Where(s => sponsorIds.Contains(s.Id) && s.Kind == CommitmentKind.Fixed && s.SponsorshipId == null
                    && s.Status != CommitmentStatus.Ended)
                .ToListAsync(ct);
            Dictionary<Guid, int> counts = await (
                    from sh in db.EnrollmentShares
                    join en in db.ProgramEnrollments.ApplyFundScope(db, fundContext) on sh.EnrollmentId equals en.Id
                    where sh.IsActive && en.Status != EnrollmentStatus.Exited && sponsorIds.Contains(sh.ProgramSponsorId)
                    group sh by sh.ProgramSponsorId into g
                    select new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count, ct);
            foreach (ProgramSponsor sponsor in sponsors)
            {
                decimal percent = shares.First(s => s.ProgramSponsorId == sponsor.Id).Percent;
                int n = Math.Max(1, counts.GetValueOrDefault(sponsor.Id));
                decimal by = decimal.Round(sponsor.MonthlyAmount * percent / 100m / n, 2);
                if (by > 0)
                {
                    Result reduced = sponsor.Reduce(by);
                    if (reduced.IsFailure)
                    {
                        return reduced;
                    }

                    ProgramRules.Record(db, command.ProgramId, ProgramEventKind.SponsorAmended, sponsor.Id,
                        $"تخفيض {by:0.00} بخروج مستفيد", ProgramRules.UserId(currentUser), clock);
                }
            }
        }

        Result exited = e.Exit(ProgramRules.Today(clock), command.Reason, settlement);
        if (exited.IsFailure)
        {
            return exited;
        }

        foreach (EnrollmentShare share in shares)
        {
            share.Retire();
        }

        // SE-2: an exited family receives nothing more - its support entries end today.
        List<SupportEntry> entries = await db.SupportEntries
            .Where(x => x.EnrollmentId == e.Id && x.Status != SupportEntryStatus.Ended).ToListAsync(ct);
        foreach (SupportEntry entry in entries)
        {
            Result ended = entry.End(ProgramRules.Today(clock));
            if (ended.IsFailure)
            {
                return ended;
            }
        }

        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.Exited, e.Id, command.Reason, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ExitEnrollmentValidator : AbstractValidator<ExitEnrollmentCommand>
{
    public ExitEnrollmentValidator()
    {
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الخروج مطلوب.").MaximumLength(500);
        RuleFor(c => c.Settlement).Must(s => s is "ToPool" or "ReduceSponsor").WithMessage("اختر ما يحدث لحصة الكفيل.");
    }
}

/// <summary>Replaces an enrollment's shares: the old rows are retired, new ones added (BR-007).</summary>
internal sealed class SetEnrollmentSharesHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<SetEnrollmentSharesCommand>
{
    public async Task<Result> HandleAsync(SetEnrollmentSharesCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        Result<ProgramEnrollment> found = await EnrollmentRules.LoadWritableAsync(db, fundContext, command.ProgramId, command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        ProgramEnrollment e = found.Value!;
        if (!e.IsLive)
        {
            return ProgramErrors.EnrollmentInvalidTransition;
        }

        Result check = await EnrollmentRules.CheckSharesAsync(db, fundContext, command.ProgramId, command.Shares, ct);
        if (check.IsFailure)
        {
            return check;
        }

        List<EnrollmentShare> old = await db.EnrollmentShares.Where(s => s.EnrollmentId == e.Id && s.IsActive).ToListAsync(ct);
        foreach (EnrollmentShare share in old)
        {
            share.Retire();
        }

        Result added = EnrollmentRules.AddShares(db, e.Id, command.Shares);
        if (added.IsFailure)
        {
            return added;
        }

        string note = string.Join("، ", command.Shares.Select(s => $"{s.Percent:0.##}%"));
        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.SharesChanged, e.Id, note, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetEnrollmentSharesValidator : AbstractValidator<SetEnrollmentSharesCommand>
{
    public SetEnrollmentSharesValidator()
    {
        RuleFor(c => c.Shares).NotNull().Must(s => s.Count <= 20).WithMessage("عدد الحصص كبير.");
        RuleForEach(c => c.Shares).ChildRules(s =>
        {
            s.RuleFor(x => x.ProgramSponsorId).NotEmpty();
            s.RuleFor(x => x.Percent).InclusiveBetween(0.01m, 100m).WithMessage("نسبة الحصة بين 0.01 و100.");
        });
    }
}
