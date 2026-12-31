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
using Finance.Contracts;
using Finance.Contracts.Events;
using Finance.Contracts.Funds;
using Finance.Contracts.Parties;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Spn;

// ---------- validators ----------

internal sealed class RecordSpnPaymentValidator : AbstractValidator<RecordSpnPaymentCommand>
{
    public RecordSpnPaymentValidator()
    {
        RuleFor(x => x.MemberId).NotEmpty().WithMessage("اختر الكفيل.");
        RuleFor(x => x.Amount).GreaterThan(0).WithMessage("المبلغ أكبر من صفر.").LessThanOrEqualTo(10_000_000)
            .WithMessage("المبلغ 10,000,000 على الأكثر.").PrecisionScale(18, 2, true).WithMessage("المبلغ بخانتين عشريتين على الأكثر.");
        RuleFor(x => x.Reference).MaximumLength(100).WithMessage("المرجع 100 حرف على الأكثر.");
        RuleFor(x => x.Notes).MaximumLength(1000).WithMessage("الملاحظات 1000 حرف على الأكثر.");
    }
}

internal sealed class DecideSpnPaymentValidator : AbstractValidator<DecideSpnPaymentCommand>
{
    public DecideSpnPaymentValidator()
    {
        RuleFor(x => x.Note).NotEmpty().When(x => !x.Approve).WithMessage("اذكر سبب الرفض.");
        RuleFor(x => x.Note).MaximumLength(500).WithMessage("الملاحظة 500 حرف على الأكثر.");
    }
}

internal sealed class CancelSpnPaymentValidator : AbstractValidator<CancelSpnPaymentCommand>
{
    public CancelSpnPaymentValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("اذكر سبب الإلغاء.").MaximumLength(500).WithMessage("السبب 500 حرف على الأكثر.");
}

internal sealed class GetSpnPaymentsValidator : AbstractValidator<GetSpnPaymentsQuery>
{
    public GetSpnPaymentsValidator()
    {
        RuleFor(x => x.Status).Must(s => s is null || SpnRules.TryParse(s, out SponsorPaymentStatus _)).WithMessage("حالة الدفعة غير صحيحة.");
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).When(x => x.From is not null && x.To is not null)
            .WithMessage("تاريخ النهاية لا يسبق البداية.");
        this.ApplyOptionalPagingRules(x => x.Page, x => x.PageSize);
    }
}

internal sealed class GetSpnMemberStatementValidator : AbstractValidator<GetSpnMemberStatementQuery>
{
    public GetSpnMemberStatementValidator() =>
        RuleFor(x => x).Must(x => x.From is null || x.To is null || x.To >= x.From && x.To.Value.DayNumber - x.From.Value.DayNumber <= 731)
            .WithMessage("المدة سنتان على الأكثر، والنهاية لا تسبق البداية.");
}

// ---------- commands ----------

/// <summary>Records a sponsor's payment (Pending). The sponsorship must be live and the sponsor one of its members and not
/// stopped; the payment goes to the program's pocket.</summary>
internal sealed class RecordSpnPaymentHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, ISupplierDirectory suppliers)
    : ICommandHandler<RecordSpnPaymentCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RecordSpnPaymentCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "Sponsorships", [command.SponsorshipId], ct);
        Sponsorship? sponsorship = await db.Sponsorships.FirstOrDefaultAsync(s => s.Id == command.SponsorshipId, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        if (!sponsorship.IsLive)
        {
            return sponsorship.Status == SponsorshipStatus.Closed ? SponsorErrors.SponsorshipClosed : SponsorErrors.SponsorshipNotActive;
        }

        SponsorshipMember? member = await db.SponsorshipMembers.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == command.MemberId && m.SponsorshipId == sponsorship.Id, ct);
        if (member is null)
        {
            return SponsorErrors.MemberNotFound;
        }

        if ((await suppliers.GetAsync([member.SupplierId], ct)).Any(s => !s.IsActive))
        {
            return SponsorErrors.SponsorInactive;
        }

        if (command.PaidOn > OrganizationCalendar.Today(timeProvider))
        {
            return SponsorErrors.FutureDate;
        }

        Guid employee = SpnRules.Employee(currentUser);
        string number = await DocumentNumbering.NextAsync(db, "spn", SponsorPayment.NumberSequence, SponsorPayment.NumberPrefix, 6, ct);
        Result<SponsorPayment> created = SponsorPayment.Create(
            number, sponsorship.Id, member.Id, member.SupplierId, sponsorship.FundId, command.Amount, command.PaidOn, command.Reference,
            command.Notes, employee);
        if (created.IsFailure)
        {
            return created.Error;
        }

        SponsorPayment payment = created.Value!;
        db.SponsorPayments.Add(payment);
        SpnRules.Record(db, SpnSubject.Payment, payment.Id, sponsorship.Id, null, "recorded",
            $"سُجّلت دفعة {number} بمبلغ {payment.Amount:0.##}", employee, timeProvider);
        await db.SaveChangesAsync(ct);
        return payment.Id;
    }
}

/// <summary>APPROVALS-REMOVED: «تأكيد» a Pending payment in one action (SponsorPayments.Record). Approved = in the fund balance.</summary>
internal sealed class DecideSpnPaymentHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, ISponsorshipPosting posting)
    : ICommandHandler<DecideSpnPaymentCommand>
{
    public async Task<Result> HandleAsync(DecideSpnPaymentCommand command, CancellationToken ct)
    {
        // PTY decision 14: an account picked = post the income at once, which needs Finance.Transactions.Submit.
        if (command.Approve && command.AccountId is not null && !currentUser.HasPermission(FinancePermissions.Transactions.Submit))
        {
            return SponsorErrors.PostNotPermitted;
        }

        await SpnRules.LockAsync(db, "SponsorPayments", [command.Id], ct);
        SponsorPayment? payment = await db.SponsorPayments.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (payment is null)
        {
            return SponsorErrors.PaymentNotFound;
        }

        if (payment.Status != SponsorPaymentStatus.Pending)
        {
            return SponsorErrors.PaymentNotPending;
        }

        Guid employee = SpnRules.Employee(currentUser);
        Result decided = payment.Decide(command.Approve, employee, command.Note, timeProvider.GetUtcNow().UtcDateTime);
        if (decided.IsFailure)
        {
            return decided;
        }

        SpnRules.Record(db, SpnSubject.Payment, payment.Id, payment.SponsorshipId, null, command.Approve ? "approved" : "rejected",
            command.Approve ? $"أُكّدت الدفعة {payment.Number}" : $"رُفضت الدفعة {payment.Number}: {command.Note?.Trim()}", employee, timeProvider);
        if (command.Approve)
        {
            // INT-1: the confirmed money reaches Finance as a Draft income (account chosen there).
            string sponsorshipNumber = await db.Sponsorships.Where(s => s.Id == payment.SponsorshipId)
                .Select(s => s.Number).FirstAsync(ct);
            var confirmed = new SponsorPaymentConfirmed(Guid.CreateVersion7(), timeProvider.GetUtcNow(), payment.Id,
                payment.Number, payment.SponsorshipId, sponsorshipNumber, payment.FundId, payment.SupplierId, payment.Amount,
                payment.PaidOn, payment.Reference);
            if (command.AccountId is { } accountId)
            {
                // Decision 14: posted in this same transaction - a refusal fails the whole confirm.
                Result<Guid> posted = await posting.PostPaymentAsync(db, confirmed, accountId, employee, ct);
                if (posted.IsFailure)
                {
                    return posted.Error;
                }
            }

            db.Outbox().Enqueue(confirmed);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class CancelSpnPaymentHandler(BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelSpnPaymentCommand>
{
    public async Task<Result> HandleAsync(CancelSpnPaymentCommand command, CancellationToken ct)
    {
        await SpnRules.LockAsync(db, "SponsorPayments", [command.Id], ct);
        SponsorPayment? payment = await db.SponsorPayments.FirstOrDefaultAsync(p => p.Id == command.Id, ct);
        if (payment is null)
        {
            return SponsorErrors.PaymentNotFound;
        }

        Guid employee = SpnRules.Employee(currentUser);
        Result cancelled = payment.Cancel(employee, command.Reason, timeProvider.GetUtcNow().UtcDateTime);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        SpnRules.Record(db, SpnSubject.Payment, payment.Id, payment.SponsorshipId, null, "cancelled",
            $"أُلغيت الدفعة {payment.Number}: {command.Reason.Trim()}", employee, timeProvider);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- reads ----------

internal sealed class GetSpnPaymentsHandler(
    BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider,
    ISponsorshipMoneyReader sponsorshipMoney)
    : IQueryHandler<GetSpnPaymentsQuery, IReadOnlyList<SpnPaymentItem>>
{
    public async Task<Result<IReadOnlyList<SpnPaymentItem>>> HandleAsync(GetSpnPaymentsQuery query, CancellationToken ct)
    {
        _ = timeProvider;
        IQueryable<SponsorPayment> rows = db.SponsorPayments.AsNoTracking();
        if (query.SponsorshipId is { } sponsorshipId)
        {
            rows = rows.Where(p => p.SponsorshipId == sponsorshipId);
        }

        if (query.MemberId is { } memberId)
        {
            rows = rows.Where(p => p.MemberId == memberId);
        }

        if (query.SupplierId is { } supplierId)
        {
            rows = rows.Where(p => p.SupplierId == supplierId);
        }

        if (query.FundId is { } fundId)
        {
            rows = rows.Where(p => p.FundId == fundId);
        }

        if (query.Status is not null && SpnRules.TryParse(query.Status, out SponsorPaymentStatus status))
        {
            rows = rows.Where(p => p.Status == status);
        }

        if (query.From is { } from)
        {
            rows = rows.Where(p => p.PaidOn >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(p => p.PaidOn <= to);
        }

        PagedList<SponsorPayment> page = await rows.OrderByDescending(p => p.PaidOn).ThenByDescending(p => p.Number).ThenBy(p => p.Id)
            .ToPagedListAsync(query.Page, query.PageSize, ct);
        List<SpnPaymentItem> items = await SpnPaymentReads.ItemsAsync(db, funds, suppliers, currentUser, sponsorshipMoney, page, ct);
        return new PagedList<SpnPaymentItem>(items, page.TotalCount);
    }
}

internal sealed class GetSpnPaymentHandler(
    BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers, ICurrentUser currentUser, ISponsorshipMoneyReader sponsorshipMoney)
    : IQueryHandler<GetSpnPaymentQuery, SpnPaymentItem>
{
    public async Task<Result<SpnPaymentItem>> HandleAsync(GetSpnPaymentQuery query, CancellationToken ct)
    {
        SponsorPayment? payment = await db.SponsorPayments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == query.Id, ct);
        return payment is null
            ? SponsorErrors.PaymentNotFound
            : (await SpnPaymentReads.ItemsAsync(db, funds, suppliers, currentUser, sponsorshipMoney, [payment], ct))[0];
    }
}

internal static class SpnPaymentReads
{
    /// <summary>PTY close-out B: <c>FinanceState</c> - where a confirmed payment's income stands in Finance (one state read for the
    /// page, never per row): Posted / Waiting (a Draft, or not delivered yet) / Rejected / Cancelled / Reversed; null while
    /// the payment isn't confirmed (no Finance document is expected).</summary>
    public static async Task<List<SpnPaymentItem>> ItemsAsync(
        BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers, ICurrentUser currentUser, ISponsorshipMoneyReader sponsorshipMoney,
        IReadOnlyList<SponsorPayment> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        Guid[] spsIds = [.. rows.Select(p => p.SponsorshipId).Distinct()];
        var sponsorships = await db.Sponsorships.AsNoTracking().Where(s => spsIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Number, s.NameAr }).ToDictionaryAsync(s => s.Id, ct);
        var names = (await suppliers.GetAsync([.. rows.Select(p => p.SupplierId).Distinct()], ct)).ToDictionary(s => s.Id, s => s.NameAr);
        var fundNames = (await funds.GetAsync([.. rows.Select(p => p.FundId).Distinct()], ct)).ToDictionary(f => f.Id, f => f.NameAr);
        bool approver = currentUser.HasPermission(BeneficiariesPermissions.SponsorPayments.Record);
        IReadOnlyDictionary<Guid, SponsorshipDocumentState> states = await SpnFinanceStates.ReadAsync(
            sponsorshipMoney, rows.Where(p => p.Status == SponsorPaymentStatus.Approved).Select(p => p.Id), ct);
        return [.. rows.Select(p =>
        {
            var sps = sponsorships.GetValueOrDefault(p.SponsorshipId);
            return new SpnPaymentItem(
                p.Id, p.Number, p.SponsorshipId, sps?.Number ?? "—", sps?.NameAr ?? "—", p.MemberId, p.SupplierId, names.GetValueOrDefault(p.SupplierId),
                p.FundId, fundNames.GetValueOrDefault(p.FundId), p.Amount, p.PaidOn, p.Status.ToString(), p.Reference, p.Notes, p.RecordedBy,
                p.CreatedAtUtc, p.DecidedBy, p.DecidedAtUtc, p.DecisionNote,
                approver && p.Status == SponsorPaymentStatus.Pending, SpnFinanceStates.Name(states, p.Id));
        })];
    }
}

/// <summary>PTY close-out B: the Finance state of SPN documents, read once per page through Finance's own contract.</summary>
internal static class SpnFinanceStates
{
    public static async Task<IReadOnlyDictionary<Guid, SponsorshipDocumentState>> ReadAsync(
        ISponsorshipMoneyReader reader, IEnumerable<Guid> sourceIds, CancellationToken ct)
    {
        Guid[] ids = [.. sourceIds.Distinct()];
        return ids.Length == 0 ? new Dictionary<Guid, SponsorshipDocumentState>() : await reader.GetDocumentStatesAsync(ids, ct);
    }

    /// <summary>The money really left the pocket: only this counts as paid (association_docs#222).</summary>
    public static bool IsPaid(IReadOnlyDictionary<Guid, SponsorshipDocumentState> states, Guid id) =>
        states.GetValueOrDefault(id) == SponsorshipDocumentState.Posted;

    /// <summary>«بانتظار الترحيل»: a Draft, or not delivered yet.</summary>
    public static bool IsWaiting(IReadOnlyDictionary<Guid, SponsorshipDocumentState> states, Guid id) =>
        states.GetValueOrDefault(id) is SponsorshipDocumentState.None or SponsorshipDocumentState.Waiting;

    /// <summary>The document ended with nothing paid.</summary>
    public static bool IsUndone(IReadOnlyDictionary<Guid, SponsorshipDocumentState> states, Guid id) =>
        states.GetValueOrDefault(id) is SponsorshipDocumentState.Rejected or SponsorshipDocumentState.Cancelled or SponsorshipDocumentState.Reversed;

    /// <summary>The confirmed payments whose document ended with no money in the pocket (cancelled, rejected or reversed in Finance): they
    /// are never counted as paid.</summary>
    public static async Task<Guid[]> UndonePaymentsAsync(ISponsorshipMoneyReader reader, IQueryable<SponsorPayment> payments, CancellationToken ct)
    {
        List<Guid> ids = await payments.Where(p => p.Status == SponsorPaymentStatus.Approved).Select(p => p.Id).ToListAsync(ct);
        IReadOnlyDictionary<Guid, SponsorshipDocumentState> states = await ReadAsync(reader, ids, ct);
        return [.. ids.Where(id => IsUndone(states, id))];
    }

    /// <summary>The state's name, None (the outbox has not delivered the document yet) shown as Waiting; null when the
    /// document isn't one that goes to Finance.</summary>
    public static string? Name(IReadOnlyDictionary<Guid, SponsorshipDocumentState> states, Guid id) =>
        states.TryGetValue(id, out SponsorshipDocumentState s)
            ? (s == SponsorshipDocumentState.None ? SponsorshipDocumentState.Waiting : s).ToString()
            : null;
}

/// <summary>SPN: a sponsorship's sponsors' figures as of today, from <see cref="SpnDues"/> and <see cref="SpnCover"/>.</summary>
internal static class SpnMoneyReads
{
    public static async Task<List<SpnMemberMoney>> MembersAsync(
        BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, ISupplierDirectory suppliers, IReadOnlyList<SponsorshipMember> members,
        List<SpnDue> dues, DateOnly today, int graceDays, CancellationToken ct)
    {
        Guid[] memberIds = [.. members.Select(m => m.Id)];
        IQueryable<SponsorPayment> payments = db.SponsorPayments.AsNoTracking().Where(p => memberIds.Contains(p.MemberId));
        Guid[] undone = await SpnFinanceStates.UndonePaymentsAsync(sponsorshipMoney, payments, ct);
        var paid = await payments
            .Where(p => !undone.Contains(p.Id) && (p.Status == SponsorPaymentStatus.Approved || p.Status == SponsorPaymentStatus.Pending))
            .GroupBy(p => new { p.MemberId, p.Status }).Select(g => new { g.Key.MemberId, g.Key.Status, Sum = g.Sum(p => p.Amount) }).ToListAsync(ct);
        var names = (await suppliers.GetAsync([.. members.Select(m => m.SupplierId).Distinct()], ct)).ToDictionary(s => s.Id, s => s.NameAr);
        ILookup<Guid?, SpnDue> duesOf = dues.ToLookup(d => d.MemberId);
        return [.. members.Select(m =>
        {
            List<SpnDue> own = [.. duesOf[m.Id]];
            decimal approved = paid.Where(p => p.MemberId == m.Id && p.Status == SponsorPaymentStatus.Approved).Sum(p => p.Sum);
            decimal pending = paid.Where(p => p.MemberId == m.Id && p.Status == SponsorPaymentStatus.Pending).Sum(p => p.Sum);
            SpnCoverage cover = SpnCover.Apply(own, approved, today, graceDays);
            SpnDue? next = own.FirstOrDefault(d => d.Day > today);
            return new SpnMemberMoney(
                m.Id, m.SupplierId, names.GetValueOrDefault(m.SupplierId), m.Share.ToString(), m.Status.ToString(), cover.Required, approved, pending,
                cover.Late, cover.LateCount, cover.Advance, next?.Day,
                next is null ? null : own.Where(d => d.Day == next.Day).Sum(d => d.Amount));
        })];
    }
}

internal sealed class GetSpnSponsorshipMoneyHandler(
    BeneficiariesDbContext db, IFundDirectory funds, IFundCheckReader fundChecks, ISupplierDirectory suppliers, TimeProvider timeProvider,
    ISponsorshipMoneyReader sponsorshipMoney)
    : IQueryHandler<GetSpnSponsorshipMoneyQuery, SpnSponsorshipMoney>
{
    public async Task<Result<SpnSponsorshipMoney>> HandleAsync(GetSpnSponsorshipMoneyQuery query, CancellationToken ct)
    {
        Sponsorship? sponsorship = await db.Sponsorships.AsNoTracking().FirstOrDefaultAsync(s => s.Id == query.SponsorshipId, ct);
        if (sponsorship is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        List<SpnDue> dues = await SpnDues.LoadAsync(db, [sponsorship.Id], today.AddYears(1), ct);
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking().Where(m => m.SponsorshipId == sponsorship.Id)
            .OrderBy(m => m.Status).ThenBy(m => m.StartDate).ThenBy(m => m.Id).ToListAsync(ct);
        List<SpnMemberMoney> memberMoney = await SpnMoneyReads.MembersAsync(db, sponsorshipMoney, suppliers, members, dues, today, settings.GraceDays, ct);

        IQueryable<SponsorPayment> payments = db.SponsorPayments.AsNoTracking().Where(p => p.SponsorshipId == sponsorship.Id);
        Guid[] undone = await SpnFinanceStates.UndonePaymentsAsync(sponsorshipMoney, payments, ct);
        var own = await payments
            .Where(p => !undone.Contains(p.Id) && (p.Status == SponsorPaymentStatus.Approved || p.Status == SponsorPaymentStatus.Pending))
            .GroupBy(p => p.Status).Select(g => new { Status = g.Key, Sum = g.Sum(p => p.Amount) }).ToListAsync(ct);
        SpnFundMoney fund = await SpnFundMoneyReads.ForAsync(db, sponsorshipMoney, funds, fundChecks, sponsorship.FundId, ct);
        return new SpnSponsorshipMoney(
            sponsorship.Id, today, own.Where(p => p.Status == SponsorPaymentStatus.Approved).Sum(p => p.Sum), fund.Spent,
            own.Where(p => p.Status == SponsorPaymentStatus.Pending).Sum(p => p.Sum),
            dues.Where(d => d.MemberId is null && d.Day <= today).Sum(d => d.Amount), fund, memberMoney, fund.Waiting);
    }
}

internal static class SpnFundMoneyReads
{
    public static async Task<SpnFundMoney> ForAsync(
        BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, IFundDirectory funds, IFundCheckReader fundChecks, Guid fundId, CancellationToken ct)
    {
        SpnFundFigures f = (await SpnFunds.FiguresAsync(db, sponsorshipMoney, [fundId], ct))[fundId];
        string? name = (await funds.GetAsync([fundId], ct)).FirstOrDefault()?.NameAr;
        return new SpnFundMoney(
            fundId, name, f.Received, f.Spent, f.Pending, f.Received - f.Spent, await RealBalanceAsync(fundChecks, fundId, ct), f.Waiting);
    }

    /// <summary>What the fund holds in Finance; the reader leaves it null for a caller who may not see it.</summary>
    public static async Task<decimal?> RealBalanceAsync(IFundCheckReader fundChecks, Guid fundId, CancellationToken ct) =>
        (await fundChecks.CheckAsync([new FundCheckRequest(fundId, 0)], ct)).FirstOrDefault()?.Balance;
}

internal sealed class GetSpnFundMoneyHandler(
    BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, IFundDirectory funds, IFundCheckReader fundChecks) : IQueryHandler<GetSpnFundMoneyQuery, SpnFundMoney>
{
    public async Task<Result<SpnFundMoney>> HandleAsync(GetSpnFundMoneyQuery query, CancellationToken ct)
    {
        if ((await funds.GetAsync([query.FundId], ct)).Count == 0)
        {
            return SponsorErrors.FundNotFound;
        }

        return await SpnFundMoneyReads.ForAsync(db, sponsorshipMoney, funds, fundChecks, query.FundId, ct);
    }
}

internal sealed class GetSpnMemberStatementHandler(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider, ISponsorshipMoneyReader sponsorshipMoney)
    : IQueryHandler<GetSpnMemberStatementQuery, SpnMemberStatement>
{
    public async Task<Result<SpnMemberStatement>> HandleAsync(GetSpnMemberStatementQuery query, CancellationToken ct)
    {
        SponsorshipMember? member = await db.SponsorshipMembers.AsNoTracking().FirstOrDefaultAsync(m => m.Id == query.MemberId, ct);
        if (member is null)
        {
            return SponsorErrors.MemberNotFound;
        }

        Sponsorship sponsorship = await db.Sponsorships.AsNoTracking().FirstAsync(s => s.Id == member.SponsorshipId, ct);
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly to = query.To ?? today.AddMonths(3);
        DateOnly from = query.From ?? (to.AddYears(-2) > member.StartDate ? to.AddYears(-2) : member.StartDate);
        if (to < from || to.DayNumber - from.DayNumber > 731)
        {
            return SponsorErrors.RangeInvalid;
        }

        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        DateOnly horizon = to > today.AddYears(1) ? to : today.AddYears(1);
        List<SpnDue> all = await SpnDues.LoadAsync(db, [sponsorship.Id], horizon, ct);
        SpnMemberMoney money = (await SpnMoneyReads.MembersAsync(db, sponsorshipMoney, suppliers, [member], all, today, settings.GraceDays, ct))[0];

        List<SpnDue> own = [.. all.Where(d => d.MemberId == member.Id)];
        SpnCoverage cover = SpnCover.Apply(own, money.Paid, today, settings.GraceDays);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(
            db, currentUser, own.Where(d => d.NeedId is not null).Select(d => d.NeedId!.Value), ct);
        List<SpnStatementDue> dues = [];
        for (int i = 0; i < own.Count; i++)
        {
            SpnDue due = own[i];
            if (due.Day >= from && due.Day <= to)
            {
                dues.Add(new SpnStatementDue(
                    due.Day, due.NeedId, due.NeedNumber, SpnReportRules.Title(due, hidden), due.Amount, cover.Covered[i],
                    cover.Covered[i] < due.Amount && due.Day.AddDays(settings.GraceDays) < today));
            }
        }

        List<SpnStatementPayment> payments = await db.SponsorPayments.AsNoTracking()
            .Where(p => p.MemberId == member.Id && p.PaidOn >= from && p.PaidOn <= to)
            .OrderBy(p => p.PaidOn).ThenBy(p => p.Number)
            .Select(p => new SpnStatementPayment(p.Id, p.Number, p.PaidOn, p.Amount, p.Status.ToString(), p.Reference)).ToListAsync(ct);
        return new SpnMemberStatement(money, sponsorship.Id, sponsorship.Number, sponsorship.NameAr, from, to, dues, payments);
    }
}
