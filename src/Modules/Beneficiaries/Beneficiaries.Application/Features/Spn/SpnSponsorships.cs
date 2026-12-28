using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Pagination;
using BuildingBlocks.Persistence;
using BuildingBlocks.Validation;
using Finance.Contracts.Events;
using Finance.Contracts.Funds;
using Finance.Contracts.Parties;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Spn;

// ---------- validators ----------

internal sealed class SpnSponsorshipInputValidator : AbstractValidator<SpnSponsorshipInput>
{
    public SpnSponsorshipInputValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(200).WithMessage("الاسم 200 حرف على الأكثر.");
        RuleFor(x => x.TargetFamilies).InclusiveBetween(1, 100_000).When(x => x.TargetFamilies is not null)
            .WithMessage("عدد الأسر المستهدف من 1 إلى 100000.");
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate is not null)
            .WithMessage("تاريخ النهاية لا يسبق البداية.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("الملاحظات 1000 حرف على الأكثر.");
    }
}

internal sealed class SpnMemberInputValidator : AbstractValidator<SpnMemberInput>
{
    public SpnMemberInputValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty().WithMessage("اختر الكفيل.");
        RuleFor(x => x.Share).Must(v => SpnRules.TryParse<MemberShare>(v, out _)).WithMessage("طريقة المشاركة غير صحيحة.");
        RuleFor(x => x.PaysIn).Must(v => SpnRules.TryParse<PaysIn>(v, out _)).WithMessage("طريقة الدفع نقدي أو عيني.");
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(10_000_000).When(x => x.Amount is not null)
            .WithMessage("المبلغ أكبر من صفر وحتى 10000000.");
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate is not null)
            .WithMessage("تاريخ النهاية لا يسبق البداية.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("الملاحظات 1000 حرف على الأكثر.");
    }
}

internal sealed class CreateSpnSponsorshipValidator : AbstractValidator<CreateSpnSponsorshipCommand>
{
    public CreateSpnSponsorshipValidator()
    {
        RuleFor(x => x.Type).Must(v => SpnRules.TryParse<SponsorshipType>(v, out _)).WithMessage("نوع الكفالة مباشرة أو دفعة.");
        RuleFor(x => x.Sponsorship).NotNull().SetValidator(new SpnSponsorshipInputValidator());
        RuleFor(x => x.Sponsor!).SetValidator(new SpnMemberInputValidator()).When(x => x.Sponsor is not null);
    }
}

internal sealed class UpdateSpnSponsorshipValidator : AbstractValidator<UpdateSpnSponsorshipCommand>
{
    public UpdateSpnSponsorshipValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().WithMessage("الاسم مطلوب.").MaximumLength(200).WithMessage("الاسم 200 حرف على الأكثر.");
        RuleFor(x => x.TargetFamilies).InclusiveBetween(1, 100_000).When(x => x.TargetFamilies is not null)
            .WithMessage("عدد الأسر المستهدف من 1 إلى 100000.");
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).When(x => x.EndDate is not null)
            .WithMessage("تاريخ النهاية لا يسبق البداية.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("الملاحظات 1000 حرف على الأكثر.");
    }
}

internal sealed class ChangeSpnSponsorshipValidator : AbstractValidator<ChangeSpnSponsorshipCommand>
{
    public ChangeSpnSponsorshipValidator() =>
        RuleFor(x => x.Action).Must(a => a is "activate" or "suspend" or "resume").WithMessage("الإجراء تفعيل أو إيقاف أو استئناف.");
}

// The reason goes with the money: Finance asks for it when the pocket holds some (`Finance.PocketTargetRequired`).
internal sealed class CloseSpnSponsorshipValidator : AbstractValidator<CloseSpnSponsorshipCommand>
{
    public CloseSpnSponsorshipValidator() =>
        RuleFor(x => x.Reason).MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
}

internal sealed class AddSpnMemberValidator : AbstractValidator<AddSpnMemberCommand>
{
    public AddSpnMemberValidator() => RuleFor(x => x.Member).NotNull().SetValidator(new SpnMemberInputValidator());
}

internal sealed class UpdateSpnMemberValidator : AbstractValidator<UpdateSpnMemberCommand>
{
    public UpdateSpnMemberValidator()
    {
        RuleFor(x => x.PaysIn).Must(v => SpnRules.TryParse<PaysIn>(v, out _)).WithMessage("طريقة الدفع نقدي أو عيني.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("الملاحظات 1000 حرف على الأكثر.");
    }
}

internal sealed class EndSpnMemberValidator : AbstractValidator<EndSpnMemberCommand>
{
    public EndSpnMemberValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("السبب مطلوب.").MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
}

internal sealed class SetSpnMemberAmountValidator : AbstractValidator<SetSpnMemberAmountCommand>
{
    public SetSpnMemberAmountValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(10_000_000).WithMessage("المبلغ أكبر من صفر وحتى 10000000.");
        RuleFor(x => x.Reason).MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
    }
}

internal sealed class EndSpnAssignmentValidator : AbstractValidator<EndSpnAssignmentCommand>
{
    public EndSpnAssignmentValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("السبب مطلوب.").MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
}

internal sealed class GetSpnSponsorshipsValidator : AbstractValidator<GetSpnSponsorshipsQuery>
{
    public GetSpnSponsorshipsValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("البحث 100 حرف على الأكثر.");
        RuleFor(x => x.Type).Must(v => v is null || SpnRules.TryParse<SponsorshipType>(v, out _)).WithMessage("نوع الكفالة غير صحيح.");
        RuleFor(x => x.Status).Must(v => v is null || SpnRules.TryParse<SponsorshipStatus>(v, out _)).WithMessage("الحالة غير صحيحة.");
        this.ApplyOptionalPagingRules(x => x.Page, x => x.PageSize);
    }
}

// ---------- the shared member rule ----------

/// <summary>SPN: one rule for a new sponsor: exists, active, not a vendor, not already in; the share fits the type (Direct =
/// Full, one only; Batch = Fixed or Responsible); Fixed needs an amount and an active duration type; starts on or after the
/// sponsorship.</summary>
internal static class SpnMembers
{
    public static async Task<Result<SponsorshipMember>> AddAsync(
        BeneficiariesDbContext db, ISupplierDirectory suppliers, Sponsorship sponsorship, SpnMemberInput input, Guid employeeId,
        TimeProvider timeProvider, CancellationToken ct)
    {
        if (sponsorship.Status == SponsorshipStatus.Closed)
        {
            return SponsorErrors.SponsorshipClosed;
        }

        SpnRules.TryParse(input.Share, out MemberShare share);
        SpnRules.TryParse(input.PaysIn, out PaysIn paysIn);
        bool fits = sponsorship.Type == SponsorshipType.Direct ? share == MemberShare.Full : share is MemberShare.Fixed or MemberShare.Responsible;
        if (!fits)
        {
            return SponsorErrors.ShareNotAllowed;
        }

        if (input.StartDate < sponsorship.StartDate)
        {
            return SponsorErrors.DateBeforeStart;
        }

        Result sponsor = await SpnSponsors.CheckAsync(suppliers, input.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return sponsor.Error;
        }

        List<SponsorshipMember> live = await db.SponsorshipMembers
            .Where(m => m.SponsorshipId == sponsorship.Id && m.Status == MemberStatus.Active).ToListAsync(ct);
        if (live.Any(m => m.SupplierId == input.SupplierId))
        {
            return SponsorErrors.MemberExists;
        }

        if (sponsorship.Type == SponsorshipType.Direct && live.Count > 0)
        {
            return SponsorErrors.DirectNeedsOneSponsor;
        }

        // SPN-R (A2): a sponsor never sponsors a need that is for himself.
        bool isRecipient = await db.NeedAssignments.AnyAsync(
            a => a.SponsorshipId == sponsorship.Id && a.Status == AssignmentStatus.Active && a.RecipientSupplierId == input.SupplierId, ct);
        if (isRecipient)
        {
            return SponsorErrors.SelfSponsorship;
        }

        if (share == MemberShare.Fixed)
        {
            if (input.Amount is null || input.DurationTypeId is null)
            {
                return SponsorErrors.FixedAmountRequired;
            }

            DurationType? duration = await db.DurationTypes.AsNoTracking().FirstOrDefaultAsync(d => d.Id == input.DurationTypeId, ct);
            if (duration is null)
            {
                return SponsorErrors.DurationTypeNotFound;
            }

            if (!duration.IsActive)
            {
                return SponsorErrors.DurationTypeInactive;
            }
        }

        Result<SponsorshipMember> created = SponsorshipMember.Create(
            sponsorship.Id, input.SupplierId, share, paysIn, share == MemberShare.Fixed ? input.DurationTypeId : null, input.StartDate,
            input.EndDate, input.Notes);
        if (created.IsFailure)
        {
            return created.Error;
        }

        SponsorshipMember member = created.Value!;
        db.SponsorshipMembers.Add(member);
        if (share == MemberShare.Fixed)
        {
            Result<MemberAmount> amount = MemberAmount.Create(member.Id, input.Amount!.Value, input.StartDate, null, employeeId);
            if (amount.IsFailure)
            {
                return amount.Error;
            }

            db.MemberAmounts.Add(amount.Value!);
        }

        SpnRules.Record(db, SpnSubject.Sponsorship, sponsorship.Id, sponsorship.Id, null, "member-added", "أُضيف كفيل", employeeId, timeProvider);
        return member;
    }

    /// <summary>The fixed amount in force on <paramref name="day"/> (else the first one).</summary>
    public static decimal? AmountOn(IEnumerable<MemberAmount> rows, DateOnly day)
    {
        List<MemberAmount> ordered = [.. rows.OrderBy(a => a.EffectiveFrom)];
        return ordered.Count == 0 ? null : (ordered.LastOrDefault(a => a.EffectiveFrom <= day) ?? ordered[0]).Amount;
    }
}

// ---------- sponsorship commands ----------

/// <summary>Every program has a pocket of its own from its first minute: the id is made here, Finance makes the fund.</summary>
internal sealed class CreateSpnSponsorshipHandler(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateSpnSponsorshipCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSpnSponsorshipCommand command, CancellationToken ct)
    {
        SpnRules.TryParse(command.Type, out SponsorshipType type);
        SpnSponsorshipInput input = command.Sponsorship;
        if (type == SponsorshipType.Direct && command.Sponsor is null)
        {
            return SponsorErrors.DirectNeedsOneSponsor;
        }

        Guid employee = SpnRules.Employee(currentUser);
        string number = await DocumentNumbering.NextAsync(db, "spn", Sponsorship.NumberSequence, Sponsorship.NumberPrefix, 6, ct);
        Result<Sponsorship> created = Sponsorship.Create(
            number, type, input.NameAr, Guid.CreateVersion7(), input.TargetFamilies, input.StartDate, input.EndDate, input.Notes, employee);
        if (created.IsFailure)
        {
            return created.Error;
        }

        Sponsorship sponsorship = created.Value!;
        db.Sponsorships.Add(sponsorship);
        SpnSponsorshipPocket.Request(db, sponsorship, timeProvider);
        SpnRules.Record(db, SpnSubject.Sponsorship, sponsorship.Id, sponsorship.Id, null, "created", "أُنشئت الكفالة", employee, timeProvider);
        if (command.Sponsor is { } sponsorInput)
        {
            Result<SponsorshipMember> member = await SpnMembers.AddAsync(db, suppliers, sponsorship, sponsorInput, employee, timeProvider, ct);
            if (member.IsFailure)
            {
                return member.Error;
            }
        }

        await db.SaveChangesAsync(ct);
        return sponsorship.Id;
    }
}

/// <summary>Finance makes a program's pocket, or renames the one it has, from the same request.</summary>
internal static class SpnSponsorshipPocket
{
    public static void Request(BeneficiariesDbContext db, Sponsorship sponsorship, TimeProvider timeProvider) =>
        db.Outbox().Enqueue(new SponsorshipFundRequested(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), sponsorship.FundId, sponsorship.Number, sponsorship.NameAr));
}

internal sealed class UpdateSpnSponsorshipHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateSpnSponsorshipCommand>
{
    public async Task<Result> HandleAsync(UpdateSpnSponsorshipCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "Sponsorships", [command.Id], ct);
        Sponsorship? sponsorship = await db.Sponsorships.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        if (command.TargetFamilies is { } target)
        {
            int families = await db.NeedAssignments.Where(a => a.SponsorshipId == command.Id && a.Status == AssignmentStatus.Active)
                .Select(a => a.FamilyId ?? a.RecipientSupplierId).Distinct().CountAsync(ct);
            if (target < families)
            {
                return SponsorErrors.TargetReached;
            }
        }

        if (sponsorship.Status != SponsorshipStatus.Draft && command.EndDate != sponsorship.EndDate
            && command.EndDate is { } end && end < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast;
        }

        string nameBefore = sponsorship.NameAr;
        Result updated = sponsorship.Update(command.NameAr, command.TargetFamilies, command.StartDate, command.EndDate, command.Notes);
        if (updated.IsFailure)
        {
            return updated;
        }

        if (sponsorship.NameAr != nameBefore)
        {
            SpnSponsorshipPocket.Request(db, sponsorship, timeProvider);
        }

        SpnRules.Record(db, SpnSubject.Sponsorship, sponsorship.Id, sponsorship.Id, null, "updated", "عُدّلت الكفالة",
            SpnRules.Employee(currentUser), timeProvider);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ChangeSpnSponsorshipHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ChangeSpnSponsorshipCommand>
{
    public async Task<Result> HandleAsync(ChangeSpnSponsorshipCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "Sponsorships", [command.Id], ct);
        Sponsorship? sponsorship = await db.Sponsorships.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        Result changed;
        string note;
        switch (command.Action)
        {
            case "activate":
                List<MemberShare> shares = await db.SponsorshipMembers
                    .Where(m => m.SponsorshipId == sponsorship.Id && m.Status == MemberStatus.Active).Select(m => m.Share).ToListAsync(ct);
                if (sponsorship.Type == SponsorshipType.Direct && (shares.Count != 1 || shares[0] != MemberShare.Full))
                {
                    return SponsorErrors.DirectNeedsOneSponsor;
                }

                if (sponsorship.Type == SponsorshipType.Batch && shares.Count == 0)
                {
                    return SponsorErrors.BatchNeedsSponsor;
                }

                changed = sponsorship.Activate();
                note = "فُعّلت الكفالة";
                break;
            case "suspend":
                changed = sponsorship.Suspend();
                note = "أُوقفت الكفالة";
                break;
            default:
                changed = sponsorship.Resume();
                note = "استُؤنفت الكفالة";
                break;
        }

        if (changed.IsFailure)
        {
            return changed;
        }

        SpnRules.Record(db, SpnSubject.Sponsorship, sponsorship.Id, sponsorship.Id, null, command.Action, note, SpnRules.Employee(currentUser), timeProvider);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>«إغلاق البرنامج»: the program ends and its pocket stops in one transaction, with what is left moved to the fund the user
/// chose (association_docs#221). An empty pocket asks nothing.</summary>
internal sealed class CloseSpnSponsorshipHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, ISponsorshipPosting posting, ISponsorshipMoneyReader sponsorshipMoney)
    : ICommandHandler<CloseSpnSponsorshipCommand>
{
    public async Task<Result> HandleAsync(CloseSpnSponsorshipCommand command, CancellationToken ct)
    {
        if (command.On < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast;
        }

        await SpnRules.LockAsync(db, "Sponsorships", [command.Id], ct);
        Sponsorship? sponsorship = await db.Sponsorships.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        Guid employee = SpnRules.Employee(currentUser);
        string reason = string.IsNullOrWhiteSpace(command.Reason) ? "أُغلق البرنامج" : command.Reason;
        Result closed = await SpnLifecycle.CloseAsync(db, sponsorshipMoney, sponsorship, command.On, reason, employee, timeProvider, ct);
        if (closed.IsFailure)
        {
            return closed;
        }

        // Saved first: Finance's part runs on this transaction and may refuse the whole of it.
        await db.SaveChangesAsync(ct);
        Result pocket = await posting.ClosePocketAsync(
            db, new PocketClose(sponsorship.FundId, sponsorship.Number, sponsorship.NameAr, command.ToFundId, command.Reason), employee, ct);
        if (pocket.IsFailure)
        {
            return pocket;
        }

        return Result.Success();
    }
}

internal sealed class GetSpnCloseCheckHandler(BeneficiariesDbContext db, ISponsorshipPosting posting)
    : IQueryHandler<GetSpnCloseCheckQuery, SpnCloseCheck>
{
    public async Task<Result<SpnCloseCheck>> HandleAsync(GetSpnCloseCheckQuery query, CancellationToken ct)
    {
        Guid? fundId = await db.Sponsorships.AsNoTracking().Where(s => s.Id == query.Id).Select(s => (Guid?)s.FundId).FirstOrDefaultAsync(ct);
        if (fundId is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        PocketCloseCheck check = await posting.GetCloseCheckAsync(fundId.Value, ct);
        return new SpnCloseCheck(
            check.HasMoney, check.Waiting, check.CanMove, check.Balance, [.. check.Parts.Select(p => new SpnCloseCheckPart(p.AccountNameAr, p.Amount))]);
    }
}

// ---------- members ----------

internal sealed class AddSpnMemberHandler(BeneficiariesDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<AddSpnMemberCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddSpnMemberCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "Sponsorships", [command.SponsorshipId], ct);
        Sponsorship? sponsorship = await db.Sponsorships.FirstOrDefaultAsync(s => s.Id == command.SponsorshipId, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        Result<SponsorshipMember> member = await SpnMembers.AddAsync(
            db, suppliers, sponsorship, command.Member, SpnRules.Employee(currentUser), timeProvider, ct);
        if (member.IsFailure)
        {
            return member.Error;
        }

        await db.SaveChangesAsync(ct);
        return member.Value!.Id;
    }
}

internal sealed class UpdateSpnMemberHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<UpdateSpnMemberCommand>
{
    public async Task<Result> HandleAsync(UpdateSpnMemberCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "SponsorshipMembers", [command.MemberId], ct);
        SponsorshipMember? member = await db.SponsorshipMembers.FirstOrDefaultAsync(m => m.Id == command.MemberId, ct);
        if (member is null)
        {
            return SponsorErrors.MemberNotFound;
        }

        if (command.EndDate != member.EndDate && command.EndDate is { } end && end < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast;
        }

        SpnRules.TryParse(command.PaysIn, out PaysIn paysIn);
        Result updated = member.Update(paysIn, command.EndDate, command.Notes);
        if (updated.IsFailure)
        {
            return updated;
        }

        SpnRules.Record(db, SpnSubject.Sponsorship, member.SponsorshipId, member.SponsorshipId, null, "member-updated", "عُدّلت بيانات كفيل",
            SpnRules.Employee(currentUser), timeProvider);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class EndSpnMemberHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<EndSpnMemberCommand>
{
    public async Task<Result> HandleAsync(EndSpnMemberCommand command, CancellationToken ct)
    {
        if (command.On < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast;
        }

        Guid? spsId = await db.SponsorshipMembers.Where(m => m.Id == command.MemberId).Select(m => (Guid?)m.SponsorshipId).FirstOrDefaultAsync(ct);
        if (spsId is null)
        {
            return SponsorErrors.MemberNotFound;
        }

        await SpnRules.LockAsync(db, "Sponsorships", [spsId.Value], ct);
        await SpnRules.LockAsync(db, "SponsorshipMembers", [command.MemberId], ct);
        SponsorshipMember member = await db.SponsorshipMembers.FirstAsync(m => m.Id == command.MemberId, ct);
        Result ended = SpnLifecycle.EndMember(db, member, command.On, command.Reason, SpnRules.Employee(currentUser), timeProvider);
        if (ended.IsFailure)
        {
            return ended;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SetSpnMemberAmountHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<SetSpnMemberAmountCommand>
{
    public async Task<Result> HandleAsync(SetSpnMemberAmountCommand command, CancellationToken ct)
    {
        Guid? spsId = await db.SponsorshipMembers.AsNoTracking().Where(m => m.Id == command.MemberId).Select(m => (Guid?)m.SponsorshipId).FirstOrDefaultAsync(ct);
        if (spsId is null)
        {
            return SponsorErrors.MemberNotFound;
        }

        await SpnRules.LockAsync(db, "Sponsorships", [spsId.Value], ct);
        await SpnRules.LockAsync(db, "SponsorshipMembers", [command.MemberId], ct);
        SponsorshipStatus status = await db.Sponsorships.Where(s => s.Id == spsId.Value).Select(s => s.Status).FirstAsync(ct);
        if (status == SponsorshipStatus.Closed)
        {
            return SponsorErrors.SponsorshipClosed;
        }

        // A running sponsorship's past dues stay as they were: a new amount applies from today on (no approval step - the
        // plan asks for approval only on prices and needs).
        if (status != SponsorshipStatus.Draft && command.EffectiveFrom < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast;
        }

        SponsorshipMember member = await db.SponsorshipMembers.FirstAsync(m => m.Id == command.MemberId, ct);

        if (member.Status == MemberStatus.Ended)
        {
            return SponsorErrors.MemberEnded;
        }

        if (member.Share != MemberShare.Fixed)
        {
            return SponsorErrors.MemberNotFixed;
        }

        if (command.EffectiveFrom < member.StartDate)
        {
            return SponsorErrors.DateBeforeStart;
        }

        bool taken = await db.MemberAmounts.AnyAsync(a => a.MemberId == member.Id && a.EffectiveFrom >= command.EffectiveFrom, ct);
        if (taken)
        {
            return SponsorErrors.CostBeforeLast;
        }

        Guid employee = SpnRules.Employee(currentUser);
        Result<MemberAmount> amount = MemberAmount.Create(member.Id, command.Amount, command.EffectiveFrom, command.Reason, employee);
        if (amount.IsFailure)
        {
            return amount.Error;
        }

        db.MemberAmounts.Add(amount.Value!);
        SpnRules.Record(db, SpnSubject.Sponsorship, member.SponsorshipId, member.SponsorshipId, null, "member-amount",
            $"تغيّر مبلغ كفيل إلى {amount.Value!.Amount:0.##} من {command.EffectiveFrom.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}",
            employee, timeProvider);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- assignments ----------

internal sealed class AssignSpnNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<AssignSpnNeedCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AssignSpnNeedCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "Sponsorships", [command.SponsorshipId], ct);
        Sponsorship? sponsorship = await db.Sponsorships.FirstOrDefaultAsync(s => s.Id == command.SponsorshipId, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        if (sponsorship.Status == SponsorshipStatus.Closed)
        {
            return SponsorErrors.SponsorshipClosed;
        }

        if (command.FromDate < sponsorship.StartDate || sponsorship.EndDate is { } end && command.FromDate > end)
        {
            return SponsorErrors.DateBeforeStart;
        }

        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking()
            .Where(m => m.SponsorshipId == sponsorship.Id && m.Status == MemberStatus.Active).ToListAsync(ct);
        Guid? memberId;
        if (sponsorship.Type == SponsorshipType.Direct)
        {
            SponsorshipMember? full = members.FirstOrDefault(m => m.Share == MemberShare.Full);
            if (full is null)
            {
                return SponsorErrors.DirectNeedsOneSponsor;
            }

            memberId = full.Id;
        }
        else
        {
            memberId = command.MemberId;
            if (memberId is { } picked && !members.Any(m => m.Id == picked && m.Share == MemberShare.Responsible))
            {
                return SponsorErrors.MemberNotResponsible;
            }
        }

        await SpnRules.LockAsync(db, "SponsorNeeds", [command.NeedId], ct);
        SponsorNeed? need = await db.SponsorNeeds.FirstOrDefaultAsync(n => n.Id == command.NeedId, ct);
        if (need is null)
        {
            return SponsorErrors.NeedNotFound;
        }

        if (need.IsClosed)
        {
            return SponsorErrors.NeedClosed;
        }

        if (need.Status == SponsorNeedStatus.Sponsored
            || await db.NeedAssignments.AnyAsync(a => a.NeedId == need.Id && a.Status == AssignmentStatus.Active, ct))
        {
            return SponsorErrors.NeedAlreadyAssigned;
        }

        if (need.Status != SponsorNeedStatus.Approved)
        {
            return SponsorErrors.NeedNotApproved;
        }

        if (sponsorship.TargetFamilies is { } target)
        {
            // SPN-R: a sponsor recipient counts as one, like a family.
            List<Guid?> recipients = await db.NeedAssignments.Where(a => a.SponsorshipId == sponsorship.Id && a.Status == AssignmentStatus.Active)
                .Select(a => a.FamilyId ?? a.RecipientSupplierId).Distinct().ToListAsync(ct);
            Guid? key = need.FamilyId ?? need.RecipientSupplierId;
            if (!recipients.Contains(key) && recipients.Count >= target)
            {
                return SponsorErrors.TargetReached;
            }
        }

        // SPN-R (A2): no member of this sponsorship may be the need's recipient.
        if (need.RecipientSupplierId is { } recipientSupplier && members.Any(m => m.SupplierId == recipientSupplier))
        {
            return SponsorErrors.SelfSponsorship;
        }

        Guid employee = SpnRules.Employee(currentUser);
        Result<NeedAssignment> created = NeedAssignment.Create(
            need.Id, sponsorship.Id, need.FamilyId, need.RecipientSupplierId, memberId, command.FromDate, AssignmentSource.File, employee);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.NeedAssignments.Add(created.Value!);
        need.MarkSponsored(true);
        SpnRules.Record(db, SpnSubject.Assignment, created.Value!.Id, sponsorship.Id, need.FamilyId, "assigned",
            $"خُصّص الاحتياج {need.Number} للكفالة {sponsorship.Number}", employee, timeProvider, need.RecipientSupplierId);
        SpnRules.Record(db, SpnSubject.Need, need.Id, sponsorship.Id, need.FamilyId, "sponsored", $"كُفل عبر {sponsorship.Number}", employee, timeProvider, need.RecipientSupplierId);
        await db.SaveChangesAsync(ct);
        return created.Value.Id;
    }
}

internal sealed class ReassignSpnNeedHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ReassignSpnNeedCommand>
{
    public async Task<Result> HandleAsync(ReassignSpnNeedCommand command, CancellationToken ct)
    {
        var keys = await db.NeedAssignments.AsNoTracking().Where(a => a.Id == command.AssignmentId)
            .Select(a => new { a.NeedId, a.SponsorshipId }).FirstOrDefaultAsync(ct);
        if (keys is null)
        {
            return SponsorErrors.AssignmentNotFound;
        }

        // SPN-R: the sponsorship row first (the assign / add-member order), so the self-sponsorship check runs under it.
        await SpnRules.LockAsync(db, "Sponsorships", [keys.SponsorshipId], ct);
        await SpnRules.LockAsync(db, "SponsorNeeds", [keys.NeedId], ct);
        await SpnRules.LockAsync(db, "NeedAssignments", [command.AssignmentId], ct);
        NeedAssignment assignment = await db.NeedAssignments.FirstAsync(a => a.Id == command.AssignmentId, ct);
        if (assignment.Status == AssignmentStatus.Ended)
        {
            return SponsorErrors.AssignmentEnded;
        }

        SponsorshipType type = await db.Sponsorships.Where(s => s.Id == assignment.SponsorshipId).Select(s => s.Type).FirstAsync(ct);
        if (type != SponsorshipType.Batch)
        {
            return SponsorErrors.ShareNotAllowed;
        }

        if (command.MemberId is { } memberId)
        {
            SponsorshipMember? target = await db.SponsorshipMembers.FirstOrDefaultAsync(
                m => m.Id == memberId && m.SponsorshipId == assignment.SponsorshipId, ct);
            if (target is null)
            {
                return SponsorErrors.MemberNotFound;
            }

            if (target.Status == MemberStatus.Ended)
            {
                return SponsorErrors.MemberEnded;
            }

            if (target.Share != MemberShare.Responsible)
            {
                return SponsorErrors.MemberNotResponsible;
            }

            if (assignment.RecipientSupplierId == target.SupplierId)
            {
                return SponsorErrors.SelfSponsorship;
            }
        }

        if (assignment.MemberId == command.MemberId)
        {
            return Result.Success();
        }

        // What already fell due stays with whoever was responsible then: an assignment that has started is ended yesterday and a
        // new one carries the need from today; one that hasn't started yet just changes hands.
        Guid employee = SpnRules.Employee(currentUser);
        string word = command.MemberId is null ? "نُقل الاحتياج إلى رصيد الدفعة" : "نُقل الاحتياج إلى كفيل مسؤول";
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        if (assignment.FromDate >= today)
        {
            Result moved = assignment.Reassign(command.MemberId);
            if (moved.IsFailure)
            {
                return moved;
            }

            SpnRules.Record(db, SpnSubject.Assignment, assignment.Id, assignment.SponsorshipId, assignment.FamilyId, "reassigned", word, employee, timeProvider, assignment.RecipientSupplierId);
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        Result ended = assignment.End(today.AddDays(-1), "نُقلت المسؤولية");
        if (ended.IsFailure)
        {
            return ended;
        }

        SpnRules.Record(db, SpnSubject.Assignment, assignment.Id, assignment.SponsorshipId, assignment.FamilyId, "ended",
            "انتهى التخصيص بنقل المسؤولية", employee, timeProvider, assignment.RecipientSupplierId);
        await db.SaveChangesAsync(ct); // the live-assignment index allows one live row per need

        Result<NeedAssignment> next = NeedAssignment.Create(
            assignment.NeedId, assignment.SponsorshipId, assignment.FamilyId, assignment.RecipientSupplierId, command.MemberId, today, assignment.Source, employee);
        if (next.IsFailure)
        {
            return next.Error;
        }

        db.NeedAssignments.Add(next.Value!);
        SpnRules.Record(db, SpnSubject.Assignment, next.Value!.Id, assignment.SponsorshipId, assignment.FamilyId, "reassigned", word, employee, timeProvider, assignment.RecipientSupplierId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class EndSpnAssignmentHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<EndSpnAssignmentCommand>
{
    public async Task<Result> HandleAsync(EndSpnAssignmentCommand command, CancellationToken ct)
    {
        if (command.On < OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.DateInPast;
        }

        Guid? needId = await db.NeedAssignments.AsNoTracking().Where(a => a.Id == command.AssignmentId).Select(a => (Guid?)a.NeedId).FirstOrDefaultAsync(ct);
        if (needId is null)
        {
            return SponsorErrors.AssignmentNotFound;
        }

        await SpnRules.LockAsync(db, "SponsorNeeds", [needId.Value], ct);
        await SpnRules.LockAsync(db, "NeedAssignments", [command.AssignmentId], ct);
        NeedAssignment assignment = await db.NeedAssignments.FirstAsync(a => a.Id == command.AssignmentId, ct);

        Result ended = await SpnLifecycle.EndAssignmentAsync(db, assignment, command.On, command.Reason, SpnRules.Employee(currentUser), timeProvider, ct);
        if (ended.IsFailure)
        {
            return ended;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- reads ----------

internal static class SpnSponsorshipReads
{
    public static async Task<List<SpnSponsorshipSummary>> SummariesAsync(
        BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers, IReadOnlyList<Sponsorship> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. rows.Select(s => s.Id)];
        var live = await db.NeedAssignments.AsNoTracking().Where(a => ids.Contains(a.SponsorshipId) && a.Status == AssignmentStatus.Active)
            .Select(a => new { a.SponsorshipId, Key = a.FamilyId ?? a.RecipientSupplierId }).ToListAsync(ct);
        var members = await db.SponsorshipMembers.AsNoTracking().Where(m => ids.Contains(m.SponsorshipId) && m.Status == MemberStatus.Active)
            .Select(m => new { m.SponsorshipId, m.SupplierId }).ToListAsync(ct);
        var names = (await suppliers.GetAsync([.. members.Select(m => m.SupplierId).Distinct()], ct))
            .ToDictionary(s => s.Id, s => s.NameAr);
        var fundNames = (await funds.GetAsync([.. rows.Select(s => s.FundId).Distinct()], ct)).ToDictionary(f => f.Id, f => f.NameAr);
        ILookup<Guid, Guid?> familiesOf = live.ToLookup(a => a.SponsorshipId, a => a.Key);
        ILookup<Guid, Guid> sponsorsOf = members.ToLookup(m => m.SponsorshipId, m => m.SupplierId);

        return [.. rows.Select(s =>
        {
            List<string> sponsorNames = [.. sponsorsOf[s.Id].Select(id => names.GetValueOrDefault(id)).OfType<string>().Order()];
            return new SpnSponsorshipSummary(
                s.Id, s.Number, s.Type.ToString(), s.NameAr, s.FundId, fundNames.GetValueOrDefault(s.FundId), s.Status.ToString(), s.StartDate,
                s.EndDate, s.TargetFamilies, familiesOf[s.Id].Distinct().Count(), familiesOf[s.Id].Count(), sponsorsOf[s.Id].Count(),
                sponsorNames.Count == 0 ? null : string.Join("، ", sponsorNames.Take(3)) + (sponsorNames.Count > 3 ? $" و{sponsorNames.Count - 3} آخرون" : ""));
        })];
    }
}

internal sealed class GetSpnSponsorshipsHandler(BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers)
    : IQueryHandler<GetSpnSponsorshipsQuery, IReadOnlyList<SpnSponsorshipSummary>>
{
    public async Task<Result<IReadOnlyList<SpnSponsorshipSummary>>> HandleAsync(GetSpnSponsorshipsQuery query, CancellationToken ct)
    {
        IQueryable<Sponsorship> rows = db.Sponsorships.AsNoTracking();
        if (query.Type is not null && SpnRules.TryParse(query.Type, out SponsorshipType type))
        {
            rows = rows.Where(s => s.Type == type);
        }

        if (query.Status is not null && SpnRules.TryParse(query.Status, out SponsorshipStatus status))
        {
            rows = rows.Where(s => s.Status == status);
        }

        if (query.RecipientSupplierId is { } recipient)
        {
            rows = rows.Where(s => db.NeedAssignments.Any(a => a.SponsorshipId == s.Id && a.RecipientSupplierId == recipient));
        }

        if (query.FundId is { } fundId)
        {
            rows = rows.Where(s => s.FundId == fundId);
        }

        if (query.SupplierId is { } supplierId)
        {
            rows = rows.Where(s => db.SponsorshipMembers.Any(m => m.SponsorshipId == s.Id && m.SupplierId == supplierId));
        }

        if (query.FamilyId is { } familyId)
        {
            rows = rows.Where(s => db.NeedAssignments.Any(a => a.SponsorshipId == s.Id && a.FamilyId == familyId));
        }

        if (LikePattern.Contains(query.Search) is { } like)
        {
            rows = rows.Where(s => EF.Functions.ILike(s.Number, like, LikePattern.EscapeChar) || EF.Functions.ILike(s.NameAr, like, LikePattern.EscapeChar));
        }

        PagedList<Sponsorship> page = await rows.OrderByDescending(s => s.CreatedAtUtc).ThenByDescending(s => s.Id)
            .ToPagedListAsync(query.Page, query.PageSize, ct);
        List<SpnSponsorshipSummary> items = await SpnSponsorshipReads.SummariesAsync(db, funds, suppliers, page, ct);
        return new PagedList<SpnSponsorshipSummary>(items, page.TotalCount);
    }
}

internal sealed class GetSpnSponsorshipHandler(
    BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers, ICurrentUser currentUser,
    TimeProvider timeProvider)
    : IQueryHandler<GetSpnSponsorshipQuery, SpnSponsorshipDetail>
{
    public async Task<Result<SpnSponsorshipDetail>> HandleAsync(GetSpnSponsorshipQuery query, CancellationToken ct)
    {
        Sponsorship? sponsorship = await db.Sponsorships.AsNoTracking().FirstOrDefaultAsync(s => s.Id == query.Id, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        SpnSponsorshipSummary summary = (await SpnSponsorshipReads.SummariesAsync(db, funds, suppliers, [sponsorship], ct))[0];
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking().Where(m => m.SponsorshipId == sponsorship.Id)
            .OrderBy(m => m.Status).ThenBy(m => m.StartDate).ThenBy(m => m.Id).ToListAsync(ct);
        Guid[] memberIds = [.. members.Select(m => m.Id)];
        ILookup<Guid, MemberAmount> amounts = (await db.MemberAmounts.AsNoTracking().Where(a => memberIds.Contains(a.MemberId)).ToListAsync(ct))
            .ToLookup(a => a.MemberId);
        var contacts = (await suppliers.GetContactsAsync([.. members.Select(m => m.SupplierId).Distinct()], ct))
            .ToDictionary(c => c.Id);
        Dictionary<Guid, string> durations = await db.DurationTypes.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.NameAr, ct);
        List<NeedAssignment> assignments = await db.NeedAssignments.AsNoTracking().Where(a => a.SponsorshipId == sponsorship.Id)
            .OrderBy(a => a.Status).ThenByDescending(a => a.FromDate).ThenBy(a => a.Id).ToListAsync(ct);
        var needsOf = assignments.Where(a => a.Status == AssignmentStatus.Active && a.MemberId is not null)
            .GroupBy(a => a.MemberId!.Value).ToDictionary(g => g.Key, g => g.Count());
        List<SpnAssignmentItem> assignmentItems = await SpnReads.AssignmentsAsync(db, suppliers, currentUser, assignments, today, ct);
        List<SpnEventItem> events = await db.SpnEvents.AsNoTracking().Where(e => e.SponsorshipId == sponsorship.Id)
            .OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).Take(200).Select(e => SpnReads.Event(e)).ToListAsync(ct);

        List<SpnMemberItem> memberItems = [.. members.Select(m =>
        {
            SupplierContactRef? contact = contacts.GetValueOrDefault(m.SupplierId);
            return new SpnMemberItem(
                m.Id, m.SupplierId, contact?.NameAr, contact?.Phone, m.Share.ToString(), m.PaysIn.ToString(), m.DurationTypeId,
                m.DurationTypeId is { } d ? durations.GetValueOrDefault(d) : null, SpnMembers.AmountOn(amounts[m.Id], today), m.StartDate, m.EndDate,
                m.Status.ToString(), m.EndReason, m.Notes, needsOf.GetValueOrDefault(m.Id),
                [.. amounts[m.Id].OrderByDescending(a => a.EffectiveFrom).Select(a => new SpnMemberAmountItem(a.Id, a.Amount, a.EffectiveFrom, a.Reason, a.CreatedAtUtc))]);
        })];

        return new SpnSponsorshipDetail(summary, sponsorship.Notes, sponsorship.CloseReason, sponsorship.ClosedOn, memberItems, assignmentItems, events);
    }
}
