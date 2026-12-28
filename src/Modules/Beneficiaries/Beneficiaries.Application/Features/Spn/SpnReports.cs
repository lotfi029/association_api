using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts.Funds;
using Finance.Contracts.Parties;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Beneficiaries.Application.Features.Spn;

// ---------- validators ----------

internal sealed class GetSpnDashboardValidator : AbstractValidator<GetSpnDashboardQuery>
{
    public GetSpnDashboardValidator()
    {
        RuleFor(x => x.Filter).Must(f => f is null || SpnReportRules.Filters.Contains(f.Trim().ToLowerInvariant()))
            .WithMessage("التصفية: current أو upcoming أو late.");
        RuleFor(x => x.Days).InclusiveBetween(1, 366).When(x => x.Days is not null).WithMessage("عدد الأيام من 1 إلى 366.");
    }
}

internal sealed class GetSpnOverallReportValidator : AbstractValidator<GetSpnOverallReportQuery>
{
    public GetSpnOverallReportValidator() =>
        RuleFor(x => x.Months).InclusiveBetween(1, 24).When(x => x.Months is not null).WithMessage("عدد الشهور من 1 إلى 24.");
}

internal sealed class GetSpnSponsorStatementValidator : AbstractValidator<GetSpnSponsorStatementQuery>
{
    public GetSpnSponsorStatementValidator()
    {
        RuleFor(x => x).Must(x => x.MemberId is null != x.SponsorshipId is null).WithName("MemberId")
            .WithMessage("حدد كافلًا واحدًا أو كفالة واحدة.");
        RuleFor(x => x.Beneficiaries).Must(b => b is null || SpnReportRules.Modes.Contains(b.Trim().ToLowerInvariant()))
            .WithMessage("المستفيدون: current أو selected أو all.");
        RuleFor(x => x.FamilyIds).Must(f => f is { Count: > 0 and <= 200 })
            .When(x => string.Equals(x.Beneficiaries?.Trim(), "selected", StringComparison.OrdinalIgnoreCase))
            .WithMessage("اختر من 1 إلى 200 أسرة.");
    }
}

internal static class SpnReportRules
{
    public static readonly string[] Filters = ["current", "upcoming", "late"];
    public static readonly string[] Modes = ["current", "selected", "all"];

    /// <summary>A report range: the defaults when not given; at most 731 days.</summary>
    public static Result<(DateOnly From, DateOnly To)> Range(DateOnly? from, DateOnly? to, DateOnly defaultFrom, DateOnly defaultTo)
    {
        DateOnly f = from ?? defaultFrom;
        DateOnly t = to ?? defaultTo;
        return t < f || t.DayNumber - f.DayNumber > 731 ? SponsorErrors.RangeInvalid : (f, t);
    }

    public static DateOnly YearStart(DateOnly today) => new(today.Year, 1, 1);

    public static string Month(DateOnly day) => day.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    public static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    /// <summary>The lines of executed (or completed) orders whose execution fell in the range (Cairo days). A cash order whose money
    /// isn't posted in Finance paid nothing yet: it is left out.</summary>
    public static async Task<List<(OrderLine Line, OrderKind Kind, Guid FundId)>> SpentAsync(
        BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, DateOnly from, DateOnly to, Guid? sponsorshipId, Guid? familyId, Guid? fundId, CancellationToken ct)
    {
        DateTime start = OrganizationCalendar.LocalDayStartUtc(from);
        DateTime end = OrganizationCalendar.LocalDayStartUtc(to.AddDays(1));
        var rows = await (
            from l in db.OrderLines.AsNoTracking()
            join o in db.DisbursementOrders.AsNoTracking() on l.OrderId equals o.Id
            where (o.Status == OrderStatus.Executed || o.Status == OrderStatus.Completed) && o.ExecutedAtUtc >= start && o.ExecutedAtUtc < end
                && (sponsorshipId == null || o.SponsorshipId == sponsorshipId) && (familyId == null || l.FamilyId == familyId)
                && (fundId == null || o.FundId == fundId)
            select new { Line = l, o.Kind, o.FundId }).ToListAsync(ct);
        IReadOnlyDictionary<Guid, SponsorshipDocumentState> states = await SpnFinanceStates.ReadAsync(
            sponsorshipMoney, rows.Where(r => r.Kind == OrderKind.Cash).Select(r => r.Line.OrderId), ct);
        return [.. rows.Where(r => r.Kind != OrderKind.Cash || SpnFinanceStates.IsPaid(states, r.Line.OrderId)).Select(r => (r.Line, r.Kind, r.FundId))];
    }

    public static async Task<Dictionary<Guid, SponsorNeed>> NeedsAsync(BeneficiariesDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        Guid[] all = [.. ids.Where(i => i is not null).Select(i => i!.Value).Distinct()];
        return all.Length == 0 ? [] : await db.SponsorNeeds.AsNoTracking().Where(n => all.Contains(n.Id)).ToDictionaryAsync(n => n.Id, ct);
    }

    public static string Title(SpnDue due, HashSet<Guid> hidden) => due.NeedId is { } id && hidden.Contains(id) ? SpnReads.HiddenTitle : due.TitleAr;
}

// ---------- dashboard ----------

internal sealed class GetSpnDashboardHandler(
    BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers, TimeProvider timeProvider, ISponsorshipMoneyReader sponsorshipMoney)
    : IQueryHandler<GetSpnDashboardQuery, SpnDashboard>
{
    public async Task<Result<SpnDashboard>> HandleAsync(GetSpnDashboardQuery query, CancellationToken ct)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        string filter = query.Filter?.Trim().ToLowerInvariant() ?? "current";
        int days = query.Days ?? 30;
        DateOnly horizon = today.AddDays(days);

        IQueryable<Sponsorship> live = db.Sponsorships.AsNoTracking()
            .Where(s => s.Status == SponsorshipStatus.Active || s.Status == SponsorshipStatus.Suspended);
        if (query.FundId is { } fundId)
        {
            live = live.Where(s => s.FundId == fundId);
        }

        List<Sponsorship> sponsorships = await live.OrderBy(s => s.Number).ToListAsync(ct);
        Guid[] ids = [.. sponsorships.Select(s => s.Id)];
        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        List<SpnDue> dues = await SpnDues.LoadAsync(db, ids, horizon, ct);
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking().Where(m => ids.Contains(m.SponsorshipId)).ToListAsync(ct);
        List<SpnMemberMoney> money = await SpnMoneyReads.MembersAsync(db, sponsorshipMoney, suppliers, members, dues, today, settings.GraceDays, ct);
        var sponsorshipOf = members.ToDictionary(m => m.Id, m => m.SponsorshipId);
        var assignments = await db.NeedAssignments.AsNoTracking()
            .Where(a => ids.Contains(a.SponsorshipId) && a.Status == AssignmentStatus.Active)
            .Select(a => new { a.SponsorshipId, a.FamilyId }).ToListAsync(ct);
        var fundNames = (await funds.GetAsync([.. sponsorships.Select(s => s.FundId).Distinct()], ct)).ToDictionary(f => f.Id, f => f.NameAr);

        List<SpnDashboardRow> rows = [];
        foreach (Sponsorship s in sponsorships)
        {
            List<SpnMemberMoney> own = [.. money.Where(m => sponsorshipOf[m.MemberId] == s.Id)];
            List<SpnDue> sDues = [.. dues.Where(d => d.SponsorshipId == s.Id)];
            SpnDue? next = sDues.FirstOrDefault(d => d.Day > today);
            var sAssign = assignments.Where(a => a.SponsorshipId == s.Id).ToList();
            rows.Add(new SpnDashboardRow(
                s.Id, s.Number, s.NameAr, s.Type.ToString(), s.Status.ToString(), s.FundId, fundNames.GetValueOrDefault(s.FundId),
                sAssign.Select(a => a.FamilyId).Distinct().Count(), sAssign.Count,
                own.Sum(m => m.Required) + sDues.Where(d => d.MemberId is null && d.Day <= today).Sum(d => d.Amount),
                own.Sum(m => m.Paid), own.Sum(m => m.Late), own.Sum(m => m.LateCount), next?.Day,
                next is null ? null : sDues.Where(d => d.Day == next.Day).Sum(d => d.Amount)));
        }

        rows = filter switch
        {
            "upcoming" => [.. rows.Where(r => r.NextDueOn is { } d && d <= horizon)],
            "late" => [.. rows.Where(r => r.Late > 0)],
            _ => rows,
        };
        HashSet<Guid> shown = [.. rows.Select(r => r.SponsorshipId)];

        int pendingNeeds = await db.SponsorNeeds.CountAsync(n => n.Status == SponsorNeedStatus.PendingApproval, ct);
        int pendingCosts = await db.NeedCosts.CountAsync(c => c.Status == ChangeStatus.Proposed, ct);
        int unassigned = await db.SponsorNeeds.CountAsync(
            n => n.Status == SponsorNeedStatus.Approved && !db.NeedAssignments.Any(a => a.NeedId == n.Id && a.Status == AssignmentStatus.Active), ct);
        Guid? fund = query.FundId;
        int pendingPayments = await db.SponsorPayments.CountAsync(p => p.Status == SponsorPaymentStatus.Pending && (fund == null || p.FundId == fund), ct);
        int openOrders = await db.DisbursementOrders.CountAsync(
            o => (o.Status == OrderStatus.Prepared || o.Status == OrderStatus.Approved || o.Status == OrderStatus.Executed) && (fund == null || o.FundId == fund), ct);

        return new SpnDashboard(
            today, filter, days, rows.Count, rows.Sum(r => r.Required), rows.Sum(r => r.Collected), rows.Sum(r => r.Late),
            dues.Where(d => shown.Contains(d.SponsorshipId) && d.Day > today && d.Day <= horizon).Sum(d => d.Amount),
            pendingNeeds + pendingCosts, unassigned, pendingPayments, openOrders,
            [.. rows.OrderByDescending(r => r.Late).ThenBy(r => r.Number)]);
    }
}

// ---------- one sponsorship ----------

internal sealed class GetSpnSponsorshipReportHandler(
    BeneficiariesDbContext db, IFundDirectory funds, IFundCheckReader fundChecks, ISupplierDirectory suppliers, ICurrentUser currentUser,
    TimeProvider timeProvider, ISponsorshipMoneyReader sponsorshipMoney) : IQueryHandler<GetSpnSponsorshipReportQuery, SpnSponsorshipReport>
{
    public async Task<Result<SpnSponsorshipReport>> HandleAsync(GetSpnSponsorshipReportQuery query, CancellationToken ct)
    {
        Sponsorship? s = await db.Sponsorships.AsNoTracking().FirstOrDefaultAsync(x => x.Id == query.SponsorshipId, ct);
        if (s is null)
        {
            return SponsorErrors.SponsorshipNotFound;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<(DateOnly From, DateOnly To)> range = SpnReportRules.Range(query.From, query.To, SpnReportRules.YearStart(today), today);
        if (range.IsFailure)
        {
            return range.Error;
        }

        (DateOnly from, DateOnly to) = range.Value;
        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        List<SpnDue> dues = await SpnDues.LoadAsync(db, [s.Id], SpnReportRules.Max(to, today), ct);
        List<SpnDue> inRange = [.. dues.Where(d => d.Day >= from && d.Day <= to)];
        IQueryable<SponsorPayment> payments = db.SponsorPayments.AsNoTracking().Where(p => p.SponsorshipId == s.Id);
        Guid[] undone = await SpnFinanceStates.UndonePaymentsAsync(sponsorshipMoney, payments, ct);
        decimal collected = await payments
            .Where(p => !undone.Contains(p.Id) && p.Status == SponsorPaymentStatus.Approved && p.PaidOn >= from && p.PaidOn <= to)
            .SumAsync(p => p.Amount, ct);
        List<(OrderLine Line, OrderKind Kind, Guid FundId)> spent = await SpnReportRules.SpentAsync(db, sponsorshipMoney, from, to, s.Id, null, null, ct);

        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking().Where(m => m.SponsorshipId == s.Id)
            .OrderBy(m => m.Status).ThenBy(m => m.StartDate).ThenBy(m => m.Id).ToListAsync(ct);
        List<SpnMemberMoney> money = await SpnMoneyReads.MembersAsync(db, sponsorshipMoney, suppliers, members, dues, today, settings.GraceDays, ct);

        Dictionary<Guid, SponsorNeed> needs = await SpnReportRules.NeedsAsync(
            db, inRange.Select(d => d.NeedId).Concat(spent.Select(x => (Guid?)x.Line.NeedId)), ct);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(db, currentUser, needs.Keys, ct);
        SpnRecipientNames recipients = await SpnRecipientNames.LoadAsync(db, suppliers, needs.Values.Select(n => (n.FamilyId, n.RecipientSupplierId)), ct);
        List<SpnReportNeedRow> needRows = [.. needs.Values.OrderBy(n => n.Number).Select(n =>
        {
            var lines = spent.Where(x => x.Line.NeedId == n.Id).ToList();
            return new SpnReportNeedRow(
                n.FamilyId, recipients.FamilyNumber(n.FamilyId), recipients.FamilyName(n.FamilyId), n.Id, n.Number, hidden.Contains(n.Id) ? SpnReads.HiddenTitle : n.TitleAr,
                n.Nature.ToString(), inRange.Where(d => d.NeedId == n.Id).Sum(d => d.Amount),
                lines.Where(x => x.Kind == OrderKind.Cash).Sum(x => x.Line.Amount),
                lines.Where(x => x.Kind == OrderKind.Goods).Sum(x => x.Line.Quantity ?? 0),
                lines.Where(x => x.Kind == OrderKind.Goods).Sum(x => x.Line.Amount), recipients.Of(n.FamilyId, n.RecipientSupplierId));
        })];

        SpnFundFigures figures = (await SpnFunds.FiguresAsync(db, sponsorshipMoney, [s.FundId], ct))[s.FundId];
        decimal required = inRange.Sum(d => d.Amount);
        return new SpnSponsorshipReport(
            from, to, s.Id, s.Number, s.NameAr, s.Type.ToString(), s.Status.ToString(), s.FundId,
            (await funds.GetAsync([s.FundId], ct)).FirstOrDefault()?.NameAr, required, collected,
            spent.Where(x => x.Kind == OrderKind.Cash).Sum(x => x.Line.Amount), spent.Where(x => x.Kind == OrderKind.Goods).Sum(x => x.Line.Amount),
            figures.Received - figures.Spent, Math.Max(0, required - collected),
            [.. money.Select(m => new SpnReportMember(m.MemberId, m.SupplierNameAr, m.Share, m.Status, m.Required, m.Paid, m.Late, m.Advance, m.Paid - m.Required))],
            needRows, await SpnFundMoneyReads.RealBalanceAsync(fundChecks, s.FundId, ct));
    }
}

// ---------- one sponsor (a supplier) ----------

internal sealed class GetSpnSponsorReportHandler(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider, ISponsorshipMoneyReader sponsorshipMoney)
    : IQueryHandler<GetSpnSponsorReportQuery, SpnSponsorReport>
{
    public async Task<Result<SpnSponsorReport>> HandleAsync(GetSpnSponsorReportQuery query, CancellationToken ct)
    {
        string? name = (await suppliers.GetAsync([query.SupplierId], ct)).FirstOrDefault()?.NameAr;
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking().Where(m => m.SupplierId == query.SupplierId).ToListAsync(ct);
        if (name is null && members.Count == 0)
        {
            return SponsorErrors.SponsorNotFound;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<(DateOnly From, DateOnly To)> range = SpnReportRules.Range(query.From, query.To, SpnReportRules.YearStart(today), today);
        if (range.IsFailure)
        {
            return range.Error;
        }

        (DateOnly from, DateOnly to) = range.Value;
        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        Guid[] spsIds = [.. members.Select(m => m.SponsorshipId).Distinct()];
        List<SpnDue> all = await SpnDues.LoadAsync(db, spsIds, SpnReportRules.Max(to, today), ct);
        Guid[] memberIds = [.. members.Select(m => m.Id)];
        List<SponsorPayment> payments = await db.SponsorPayments.AsNoTracking().Where(p => memberIds.Contains(p.MemberId)).ToListAsync(ct);
        Guid[] undone = await SpnFinanceStates.UndonePaymentsAsync(
            sponsorshipMoney, db.SponsorPayments.AsNoTracking().Where(p => memberIds.Contains(p.MemberId)), ct);
        bool Paid(SponsorPayment p) => p.Status == SponsorPaymentStatus.Approved && !undone.Contains(p.Id);
        Dictionary<Guid, string> spsNumbers = await db.Sponsorships.AsNoTracking().Where(s => spsIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Number, ct);

        decimal late = 0;
        decimal advance = 0;
        List<(SpnDue Due, decimal Covered, bool IsLate)> rows = [];
        foreach (SponsorshipMember member in members)
        {
            List<SpnDue> own = [.. all.Where(d => d.MemberId == member.Id)];
            decimal approved = payments.Where(p => p.MemberId == member.Id && Paid(p)).Sum(p => p.Amount);
            SpnCoverage cover = SpnCover.Apply(own, approved, today, settings.GraceDays);
            late += cover.Late;
            advance += cover.Advance;
            for (int i = 0; i < own.Count; i++)
            {
                if (own[i].Day >= from && own[i].Day <= to)
                {
                    rows.Add((own[i], cover.Covered[i], cover.Covered[i] < own[i].Amount && own[i].Day.AddDays(settings.GraceDays) < today));
                }
            }
        }

        rows = [.. rows.OrderBy(r => r.Due.Day).ThenBy(r => r.Due.NeedNumber ?? "")];
        List<SponsorPayment> inRange = [.. payments.Where(p => p.PaidOn >= from && p.PaidOn <= to).OrderBy(p => p.PaidOn).ThenBy(p => p.Number)];
        Dictionary<Guid, SponsorNeed> needs = await SpnReportRules.NeedsAsync(db, rows.Select(r => r.Due.NeedId), ct);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(db, currentUser, needs.Keys, ct);
        Dictionary<Guid, (string Number, string NameAr)> families = await SpnOrderReads.FamiliesAsync(db, rows.Where(r => r.Due.FamilyId is not null).Select(r => r.Due.FamilyId!.Value), ct);

        List<string> months = [.. rows.Select(r => SpnReportRules.Month(r.Due.Day)).Concat(inRange.Select(p => SpnReportRules.Month(p.PaidOn)))
            .Distinct().Order()];
        List<SpnSponsorMonth> monthRows = [.. months.Select(m => new SpnSponsorMonth(
            m, rows.Where(r => SpnReportRules.Month(r.Due.Day) == m).Sum(r => r.Due.Amount),
            inRange.Where(p => Paid(p) && SpnReportRules.Month(p.PaidOn) == m).Sum(p => p.Amount),
            rows.Where(r => r.IsLate && SpnReportRules.Month(r.Due.Day) == m).Sum(r => r.Due.Amount - r.Covered)))];

        int n = 0;
        List<SpnSponsorFamily> familyRows = [.. rows.Where(r => r.Due.FamilyId is not null)
            .GroupBy(r => (Family: r.Due.FamilyId!.Value, r.Due.SponsorshipId))
            .OrderBy(g => g.Min(r => r.Due.Day)).ThenBy(g => g.Key.Family)
            .Select(g =>
            {
                n++;
                (string Number, string NameAr) family = families.GetValueOrDefault(g.Key.Family);
                return new SpnSponsorFamily(
                    query.HideNames ? null : g.Key.Family, query.HideNames ? $"أسرة {n}" : family.NameAr ?? "—",
                    query.HideNames ? null : family.Number, spsNumbers.GetValueOrDefault(g.Key.SponsorshipId) ?? "—",
                    g.Select(r => r.Due.NeedId).Distinct().Count(), g.Sum(r => r.Due.Amount));
            })];

        return new SpnSponsorReport(
            query.SupplierId, name, from, to, query.HideNames, rows.Sum(r => r.Due.Amount),
            inRange.Where(Paid).Sum(p => p.Amount), late, advance, monthRows, familyRows,
            [.. rows.Select(r => new SpnStatementDue(
                r.Due.Day, r.Due.NeedId, r.Due.NeedNumber, SpnReportRules.Title(r.Due, hidden), r.Due.Amount, r.Covered, r.IsLate))],
            [.. inRange.Select(p => new SpnStatementPayment(p.Id, p.Number, p.PaidOn, p.Amount, p.Status.ToString(), p.Reference))]);
    }
}

// ---------- one family ----------

internal sealed class GetSpnFamilyReportHandler(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider, ISponsorshipMoneyReader sponsorshipMoney)
    : IQueryHandler<GetSpnFamilyReportQuery, SpnFamilyReport>
{
    public async Task<Result<SpnFamilyReport>> HandleAsync(GetSpnFamilyReportQuery query, CancellationToken ct)
    {
        var family = await db.Families.AsNoTracking().Where(f => f.Id == query.FamilyId)
            .Select(f => new { f.Id, f.FamilyNumber, f.NameAr }).FirstOrDefaultAsync(ct);
        if (family is null)
        {
            return SponsorErrors.FamilyNotFound;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<(DateOnly From, DateOnly To)> range = SpnReportRules.Range(query.From, query.To, SpnReportRules.YearStart(today), today);
        if (range.IsFailure)
        {
            return range.Error;
        }

        (DateOnly from, DateOnly to) = range.Value;
        List<NeedAssignment> assignments = await db.NeedAssignments.AsNoTracking().Where(a => a.FamilyId == family.Id).ToListAsync(ct);
        List<SpnDue> dues = [.. (await SpnDues.LoadAsync(db, [.. assignments.Select(a => a.SponsorshipId).Distinct()], to, ct))
            .Where(d => d.FamilyId == family.Id && d.Day >= from && d.Day <= to)];
        List<(OrderLine Line, OrderKind Kind, Guid FundId)> received = await SpnReportRules.SpentAsync(db, sponsorshipMoney, from, to, null, family.Id, null, ct);

        List<SponsorNeed> needs = await db.SponsorNeeds.AsNoTracking()
            .Where(n => n.FamilyId == family.Id && n.Status != SponsorNeedStatus.Draft && n.Status != SponsorNeedStatus.Cancelled)
            .OrderBy(n => n.Number).ToListAsync(ct);
        Guid[] needIds = [.. needs.Select(n => n.Id)];
        ILookup<Guid, NeedCost> costs = (await db.NeedCosts.AsNoTracking().Where(c => needIds.Contains(c.NeedId)).ToListAsync(ct)).ToLookup(c => c.NeedId);
        Dictionary<Guid, DurationType> durations = await db.DurationTypes.AsNoTracking().ToDictionaryAsync(d => d.Id, ct);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(db, currentUser, needIds, ct);
        Dictionary<Guid, string> people = await SpnOrderReads.PeopleAsync(db, needs.Select(n => n.BeneficiaryId), ct);
        Dictionary<Guid, string> spsNumbers = await db.Sponsorships.AsNoTracking()
            .Where(s => assignments.Select(a => a.SponsorshipId).Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Number, ct);
        Dictionary<Guid, string> sponsorNames = await SpnOrderReads.MemberNamesAsync(db, suppliers, dues.Select(d => d.MemberId), ct);

        List<SpnFamilyNeedRow> rows = [];
        foreach (SponsorNeed need in needs)
        {
            List<SpnDue> own = [.. dues.Where(d => d.NeedId == need.Id)];
            var got = received.Where(x => x.Line.NeedId == need.Id).ToList();
            NeedAssignment? assignment = assignments.Where(a => a.NeedId == need.Id)
                .OrderBy(a => a.Status).ThenByDescending(a => a.FromDate).FirstOrDefault();
            decimal uncovered = 0;
            if (need.Status == SponsorNeedStatus.Approved && !assignments.Any(a => a.NeedId == need.Id && a.Status == AssignmentStatus.Active))
            {
                DurationUnit? unit = null;
                int every = 1;
                if (need.Kind == SponsorNeedKind.Repeating && need.DurationTypeId is { } d && durations.TryGetValue(d, out DurationType? duration))
                {
                    unit = duration.Unit;
                    every = duration.Every;
                }

                if (need.Kind != SponsorNeedKind.Repeating || unit is not null)
                {
                    uncovered = SponsorSchedule.Between(need.DueDate, unit, every, need.EndDate, from, to)
                        .Sum(day => SpnRules.CurrentAmount(costs[need.Id], NeedCostKind.Cost, day) ?? 0);
                }
            }

            if (own.Count == 0 && got.Count == 0 && uncovered == 0 && need.Status is SponsorNeedStatus.Ended)
            {
                continue;
            }

            Guid? payer = own.Select(x => x.MemberId).FirstOrDefault(m => m is not null);
            rows.Add(new SpnFamilyNeedRow(
                need.Id, need.Number, hidden.Contains(need.Id) ? SpnReads.HiddenTitle : need.TitleAr, need.Nature.ToString(), need.Status.ToString(),
                need.BeneficiaryId is { } p ? people.GetValueOrDefault(p) : null,
                assignment is null ? null : spsNumbers.GetValueOrDefault(assignment.SponsorshipId),
                payer is { } m ? sponsorNames.GetValueOrDefault(m) : null, own.Sum(x => x.Amount),
                got.Where(x => x.Kind == OrderKind.Cash).Sum(x => x.Line.Amount), got.Where(x => x.Kind == OrderKind.Goods).Sum(x => x.Line.Quantity ?? 0),
                got.Where(x => x.Kind == OrderKind.Goods).Sum(x => x.Line.Amount), uncovered));
        }

        return new SpnFamilyReport(
            family.Id, family.FamilyNumber, family.NameAr, from, to, rows.Sum(r => r.Due),
            rows.Sum(r => r.ReceivedCash + r.ReceivedGoodsValue), rows.Sum(r => r.Uncovered), rows);
    }
}

// ---------- the whole engine ----------

internal sealed class GetSpnOverallReportHandler(
    BeneficiariesDbContext db, IFundDirectory funds, ISupplierDirectory suppliers, ICurrentUser currentUser,
    TimeProvider timeProvider, ISponsorshipMoneyReader sponsorshipMoney) : IQueryHandler<GetSpnOverallReportQuery, SpnOverallReport>
{
    public async Task<Result<SpnOverallReport>> HandleAsync(GetSpnOverallReportQuery query, CancellationToken ct)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<(DateOnly From, DateOnly To)> range = SpnReportRules.Range(query.From, query.To, SpnReportRules.YearStart(today), today);
        if (range.IsFailure)
        {
            return range.Error;
        }

        (DateOnly from, DateOnly to) = range.Value;
        int months = query.Months ?? 6;
        DateOnly monthStart = new(today.Year, today.Month, 1);
        DateOnly forecastEnd = monthStart.AddMonths(months).AddDays(-1);
        Guid? fund = query.FundId;

        List<Sponsorship> sponsorships = await db.Sponsorships.AsNoTracking()
            .Where(s => s.Status != SponsorshipStatus.Draft && (fund == null || s.FundId == fund)).ToListAsync(ct);
        Guid[] ids = [.. sponsorships.Select(s => s.Id)];
        SponsorEngineSettings settings = await SpnRules.SettingsAsync(db, ct);
        List<SpnDue> dues = await SpnDues.LoadAsync(db, ids, SpnReportRules.Max(SpnReportRules.Max(to, today), forecastEnd), ct);
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking().Where(m => ids.Contains(m.SponsorshipId)).ToListAsync(ct);
        List<SpnMemberMoney> money = await SpnMoneyReads.MembersAsync(db, sponsorshipMoney, suppliers, members, dues, today, settings.GraceDays, ct);
        var sponsorshipOf = members.ToDictionary(m => m.Id, m => m.SponsorshipId);
        Guid[] undone = await SpnFinanceStates.UndonePaymentsAsync(
            sponsorshipMoney, db.SponsorPayments.AsNoTracking().Where(p => p.PaidOn >= from && p.PaidOn <= to && (fund == null || p.FundId == fund)), ct);
        var payments = await db.SponsorPayments.AsNoTracking()
            .Where(p => !undone.Contains(p.Id) && p.Status == SponsorPaymentStatus.Approved && p.PaidOn >= from && p.PaidOn <= to && (fund == null || p.FundId == fund))
            .Select(p => new { p.SponsorshipId, p.SupplierId, p.FundId, p.Amount }).ToListAsync(ct);
        List<(OrderLine Line, OrderKind Kind, Guid FundId)> spent = await SpnReportRules.SpentAsync(db, sponsorshipMoney, from, to, null, null, fund, ct);
        int assigned = await db.NeedAssignments.AsNoTracking().Where(a => ids.Contains(a.SponsorshipId) && a.Status == AssignmentStatus.Active)
            .Select(a => a.FamilyId).Distinct().CountAsync(ct);

        IQueryable<SponsorNeed> unsponsored = db.SponsorNeeds.AsNoTracking().Where(
            n => n.Status == SponsorNeedStatus.Approved && !db.NeedAssignments.Any(a => a.NeedId == n.Id && a.Status == AssignmentStatus.Active));
        int unsponsoredCount = await unsponsored.CountAsync(ct);
        List<SponsorNeed> firstUnsponsored = await unsponsored.OrderBy(n => n.DueDate).ThenBy(n => n.Number).Take(50).ToListAsync(ct);
        List<SpnNeedSummary> summaries = await SpnReads.NeedSummariesAsync(db, suppliers, currentUser, firstUnsponsored, today, ct);

        List<SpnDue> inRange = [.. dues.Where(d => d.Day >= from && d.Day <= to)];
        Guid[] fundIds = [.. sponsorships.Select(s => s.FundId).Distinct()];
        var fundNames = (await funds.GetAsync(fundIds, ct)).ToDictionary(f => f.Id, f => f.NameAr);
        Dictionary<Guid, SpnFundFigures> figures = await SpnFunds.FiguresAsync(db, sponsorshipMoney, fundIds, ct);
        List<SpnOverallFund> fundRows = [.. sponsorships.GroupBy(s => s.FundId).OrderBy(g => fundNames.GetValueOrDefault(g.Key)).Select(g =>
        {
            HashSet<Guid> own = [.. g.Select(s => s.Id)];
            return new SpnOverallFund(
                g.Key, fundNames.GetValueOrDefault(g.Key), g.Count(), inRange.Where(d => own.Contains(d.SponsorshipId)).Sum(d => d.Amount),
                payments.Where(p => own.Contains(p.SponsorshipId)).Sum(p => p.Amount),
                money.Where(m => own.Contains(sponsorshipOf[m.MemberId])).Sum(m => m.Late),
                spent.Where(x => x.Kind == OrderKind.Cash && x.FundId == g.Key).Sum(x => x.Line.Amount),
                figures[g.Key].Received - figures[g.Key].Spent);
        })];

        var supplierIds = payments.Select(p => p.SupplierId).Distinct().ToList();
        var names = (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(s => s.Id, s => s.NameAr);
        List<SpnTopSponsor> top = [.. payments.GroupBy(p => p.SupplierId).OrderByDescending(g => g.Sum(p => p.Amount)).ThenBy(g => g.Key).Take(10)
            .Select(g => new SpnTopSponsor(g.Key, names.GetValueOrDefault(g.Key), g.Sum(p => p.Amount),
                money.Where(m => m.SupplierId == g.Key).Sum(m => m.Late)))];

        List<SpnForecastMonth> forecast = [.. Enumerable.Range(0, months).Select(i =>
        {
            DateOnly start = monthStart.AddMonths(i);
            DateOnly end = start.AddMonths(1).AddDays(-1);
            return new SpnForecastMonth(
                SpnReportRules.Month(start), dues.Where(d => d.Day > today && d.Day >= start && d.Day <= end).Sum(d => d.Amount));
        })];

        decimal required = inRange.Sum(d => d.Amount);
        decimal collected = payments.Sum(p => p.Amount);
        return new SpnOverallReport(
            from, to, required, collected, required > 0 ? Math.Min(100, Math.Round(collected / required * 100, 1)) : 0, money.Sum(m => m.Late),
            spent.Where(x => x.Kind == OrderKind.Cash).Sum(x => x.Line.Amount), spent.Where(x => x.Kind == OrderKind.Goods).Sum(x => x.Line.Amount),
            sponsorships.Count(s => s.Status == SponsorshipStatus.Active), assigned, unsponsoredCount, fundRows, top, forecast, summaries);
    }
}

// ---------- the statement sent to a sponsor ----------

internal sealed class GetSpnSponsorStatementHandler(
    BeneficiariesDbContext db, ISupplierDirectory suppliers, ICurrentUser currentUser, TimeProvider timeProvider)
    : IQueryHandler<GetSpnSponsorStatementQuery, SpnSponsorStatement>
{
    public async Task<Result<SpnSponsorStatement>> HandleAsync(GetSpnSponsorStatementQuery query, CancellationToken ct)
    {
        List<SponsorshipMember> members;
        if (query.MemberId is { } memberId)
        {
            members = await db.SponsorshipMembers.AsNoTracking().Where(m => m.Id == memberId).ToListAsync(ct);
            if (members.Count == 0)
            {
                return SponsorErrors.MemberNotFound;
            }
        }
        else
        {
            if (!await db.Sponsorships.AnyAsync(s => s.Id == query.SponsorshipId, ct))
            {
                return SponsorErrors.SponsorshipNotFound;
            }

            members = await db.SponsorshipMembers.AsNoTracking().Where(m => m.SponsorshipId == query.SponsorshipId)
                .OrderBy(m => m.Status).ThenBy(m => m.StartDate).ThenBy(m => m.Id).ToListAsync(ct);
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly nextMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        Result<(DateOnly From, DateOnly To)> range = SpnReportRules.Range(query.From, query.To, nextMonth, nextMonth.AddMonths(1).AddDays(-1));
        if (range.IsFailure)
        {
            return range.Error;
        }

        (DateOnly from, DateOnly to) = range.Value;
        DateOnly previousFrom = from.AddDays(-(to.DayNumber - from.DayNumber + 1));
        members = [.. members.Where(m => m.StartDate <= to && (m.EndDate is null || m.EndDate >= from))];
        Guid[] spsIds = [.. members.Select(m => m.SponsorshipId).Distinct()];
        Guid[] memberIds = [.. members.Select(m => m.Id)];
        Dictionary<Guid, Sponsorship> sponsorships = await db.Sponsorships.AsNoTracking().Where(s => spsIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        List<NeedAssignment> assignments = await db.NeedAssignments.AsNoTracking().Where(a => spsIds.Contains(a.SponsorshipId)).ToListAsync(ct);
        var assignmentById = assignments.ToDictionary(a => a.Id);
        string mode = query.Beneficiaries?.Trim().ToLowerInvariant() ?? "current";
        HashSet<Guid> selected = [.. query.FamilyIds ?? []];

        List<SpnDue> dues = [.. (await SpnDues.LoadAsync(db, spsIds, to, ct)).Where(d =>
            d.Day >= from && d.Day <= to && d.MemberId is { } m && memberIds.Contains(m)
            && (d.AssignmentId is not { } a || mode switch
            {
                "selected" => d.FamilyId is { } f && selected.Contains(f),
                "all" => true,
                _ => assignmentById.TryGetValue(a, out NeedAssignment? x) && x.Status == AssignmentStatus.Active && x.FromDate <= to
                    && (x.ToDate is null || x.ToDate >= to),
            }))];

        Dictionary<Guid, SponsorNeed> needs = await SpnReportRules.NeedsAsync(db, assignments.Select(a => (Guid?)a.NeedId), ct);
        HashSet<Guid> hidden = await SpnReads.HiddenNeedIdsAsync(db, currentUser, needs.Keys, ct);
        SpnRecipientNames recipients = await SpnRecipientNames.LoadAsync(db, suppliers, assignments.Select(a => (a.FamilyId, a.RecipientSupplierId)), ct);
        Dictionary<Guid, string> labels = [];
        string Label(Guid? familyId, Guid? supplierId)
        {
            if ((familyId ?? supplierId) is not { } key)
            {
                return "—";
            }

            if (!labels.TryGetValue(key, out string? label))
            {
                label = query.HideNames ? (supplierId is null ? $"أسرة {labels.Count + 1}" : $"جهة {labels.Count + 1}") : recipients.Label(familyId, supplierId);
                labels[key] = label;
            }

            return label;
        }

        var names = (await suppliers.GetAsync([.. members.Select(m => m.SupplierId).Distinct()], ct)).ToDictionary(s => s.Id, s => s.NameAr);
        ILookup<Guid, MemberAmount> amounts = (await db.MemberAmounts.AsNoTracking().Where(a => memberIds.Contains(a.MemberId)).ToListAsync(ct))
            .ToLookup(a => a.MemberId);
        List<SpnStatementMember> memberRows = [];
        foreach (SponsorshipMember member in members)
        {
            Sponsorship s = sponsorships[member.SponsorshipId];
            List<SpnStatementLine> lines = [.. dues.Where(d => d.MemberId == member.Id)
                .GroupBy(d => (d.AssignmentId, d.Amount))
                .OrderBy(g => g.Key.AssignmentId is null ? 0 : 1).ThenBy(g => g.Min(d => d.Day)).ThenBy(g => g.First().NeedNumber ?? "")
                .Select(g =>
                {
                    SpnDue first = g.First();
                    return new SpnStatementLine(
                        query.HideNames ? null : first.FamilyId, Label(first.FamilyId, first.RecipientSupplierId), first.NeedNumber,
                        SpnReportRules.Title(first, hidden), first.Quantity, g.Key.Amount, g.Key.Amount * g.Count(), g.Count());
                })];
            memberRows.Add(new SpnStatementMember(
                member.Id, names.GetValueOrDefault(member.SupplierId), member.Share.ToString(), s.Id, s.Number, s.NameAr,
                member.Share == MemberShare.Fixed ? SpnDues.AmountOn([.. amounts[member.Id]], to) : null, lines.Sum(l => l.Amount), lines));
        }

        // changes the sponsor is told about: needs added / ended, approved price changes, his own amount changes
        HashSet<Guid> mine = [.. memberIds];
        List<NeedAssignment> scoped = [.. assignments.Where(a =>
            sponsorships[a.SponsorshipId].Type == SponsorshipType.Direct || a.MemberId is { } m && mine.Contains(m))];
        string NeedText(Guid needId) => needs.TryGetValue(needId, out SponsorNeed? n) ? (hidden.Contains(n.Id) ? SpnReads.HiddenTitle : n.TitleAr) : "—";
        List<SpnStatementChange> changes = [];
        foreach (NeedAssignment a in scoped)
        {
            string number = needs.GetValueOrDefault(a.NeedId)?.Number ?? "—";
            if (a.FromDate >= from && a.FromDate <= to)
            {
                changes.Add(new SpnStatementChange("Added", $"أُضيف الاحتياج {number} «{NeedText(a.NeedId)}» لـ{Label(a.FamilyId, a.RecipientSupplierId)}", a.FromDate, null, null, null));
            }

            if (a.ToDate is { } end && end >= previousFrom && end <= to)
            {
                changes.Add(new SpnStatementChange("Ended", $"انتهى الاحتياج {number} «{NeedText(a.NeedId)}» لـ{Label(a.FamilyId, a.RecipientSupplierId)}", end, null, null, a.EndReason));
            }
        }

        Guid[] scopedNeeds = [.. scoped.Select(a => a.NeedId).Distinct()];
        ILookup<Guid, NeedCost> costs = (await db.NeedCosts.AsNoTracking()
            .Where(c => scopedNeeds.Contains(c.NeedId) && c.Kind == NeedCostKind.Cost && c.Status == ChangeStatus.Approved).ToListAsync(ct))
            .ToLookup(c => c.NeedId);
        foreach (IGrouping<Guid, NeedCost> group in costs)
        {
            List<NeedCost> ordered = [.. group.OrderBy(c => c.EffectiveFrom).ThenBy(c => c.ProposedAtUtc)];
            for (int i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].EffectiveFrom >= previousFrom && ordered[i].EffectiveFrom <= to)
                {
                    string number = needs.GetValueOrDefault(group.Key)?.Number ?? "—";
                    changes.Add(new SpnStatementChange(
                        "CostChanged", $"تغيّرت تكلفة الاحتياج {number} «{NeedText(group.Key)}»", ordered[i].EffectiveFrom, ordered[i - 1].Amount,
                        ordered[i].Amount, ordered[i].Reason));
                }
            }
        }

        foreach (IGrouping<Guid, MemberAmount> group in amounts)
        {
            List<MemberAmount> ordered = [.. group.OrderBy(a => a.EffectiveFrom).ThenBy(a => a.CreatedAtUtc)];
            for (int i = 1; i < ordered.Count; i++)
            {
                if (ordered[i].EffectiveFrom >= previousFrom && ordered[i].EffectiveFrom <= to)
                {
                    changes.Add(new SpnStatementChange(
                        "AmountChanged", "تغيّر المبلغ الثابت", ordered[i].EffectiveFrom, ordered[i - 1].Amount, ordered[i].Amount, ordered[i].Reason));
                }
            }
        }

        return new SpnSponsorStatement(
            from, to, previousFrom, query.HideNames, memberRows.Sum(m => m.Total), memberRows,
            [.. changes.OrderBy(c => c.On).ThenBy(c => c.Kind, StringComparer.Ordinal)]);
    }
}
