using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Finance.Contracts.Parties;
using Microsoft.EntityFrameworkCore;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>One due occurrence. <see cref="MemberId"/> = who pays it (a Fixed sponsor's own amount, the direct sponsor, or a
/// batch's responsible sponsor); null = the batch pool. <see cref="AssignmentId"/> null = a Fixed sponsor's amount.</summary>
internal sealed record SpnDue(
    Guid SponsorshipId, Guid? MemberId, Guid? AssignmentId, Guid? NeedId, string? NeedNumber, Guid? FamilyId, Guid? BeneficiaryId,
    DateOnly Day, decimal Amount, string TitleAr, SponsorNeedNature? Nature, decimal? Quantity, Guid? ItemId, Guid? WarehouseId,
    bool IsCashAlternative, Guid? RecipientSupplierId = null);

/// <summary>SPN: the one place dues are computed (computed on read, never stored). A Draft sponsorship has none. A need's
/// occurrences run from its due date (every duration), inside the assignment's dates, the need's end and the sponsorship's end;
/// each is priced on its own day (the approved cost in force). A goods need whose sponsor pays in cash costs the approved cash
/// alternative in force that day, when there is one. A Fixed sponsor owes his amount in force on each of his occurrences.</summary>
internal static class SpnDues
{
    public static async Task<List<SpnDue>> LoadAsync(BeneficiariesDbContext db, IReadOnlyCollection<Guid> sponsorshipIds, DateOnly to, CancellationToken ct)
    {
        if (sponsorshipIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. sponsorshipIds.Distinct()];
        Dictionary<Guid, Sponsorship> sponsorships = await db.Sponsorships.AsNoTracking()
            .Where(s => ids.Contains(s.Id) && s.Status != SponsorshipStatus.Draft).ToDictionaryAsync(s => s.Id, ct);
        if (sponsorships.Count == 0)
        {
            return [];
        }

        Guid[] liveIds = [.. sponsorships.Keys];
        List<SponsorshipMember> members = await db.SponsorshipMembers.AsNoTracking().Where(m => liveIds.Contains(m.SponsorshipId)).ToListAsync(ct);
        Guid[] memberIds = [.. members.Select(m => m.Id)];
        ILookup<Guid, MemberAmount> amounts = (await db.MemberAmounts.AsNoTracking().Where(a => memberIds.Contains(a.MemberId)).ToListAsync(ct))
            .ToLookup(a => a.MemberId);
        List<NeedAssignment> assignments = await db.NeedAssignments.AsNoTracking().Where(a => liveIds.Contains(a.SponsorshipId)).ToListAsync(ct);
        Guid[] needIds = [.. assignments.Select(a => a.NeedId).Distinct()];
        Dictionary<Guid, SponsorNeed> needs = await db.SponsorNeeds.AsNoTracking().Where(n => needIds.Contains(n.Id)).ToDictionaryAsync(n => n.Id, ct);
        ILookup<Guid, NeedCost> costs = (await db.NeedCosts.AsNoTracking().Where(c => needIds.Contains(c.NeedId)).ToListAsync(ct)).ToLookup(c => c.NeedId);
        Dictionary<Guid, DurationType> durations = await db.DurationTypes.AsNoTracking().ToDictionaryAsync(d => d.Id, ct);
        Dictionary<Guid, List<(DateOnly From, DateOnly? To)>> pauses = await PausesAsync(db, liveIds, ct);

        List<SpnDue> dues = [];
        foreach (SponsorshipMember member in members.Where(m => m.Share == MemberShare.Fixed))
        {
            Sponsorship sponsorship = sponsorships[member.SponsorshipId];
            if (member.DurationTypeId is not { } durationId || !durations.TryGetValue(durationId, out DurationType? duration))
            {
                continue;
            }

            DateOnly? last = Min(member.EndDate, sponsorship.EndDate);
            List<MemberAmount> own = [.. amounts[member.Id]];
            foreach (DateOnly day in SponsorSchedule.Between(member.StartDate, duration.Unit, duration.Every, last, member.StartDate, to))
            {
                decimal amount = AmountOn(own, day);
                if (amount > 0 && !Paused(pauses, sponsorship.Id, day))
                {
                    dues.Add(new SpnDue(sponsorship.Id, member.Id, null, null, null, null, null, day, amount, "مبلغ ثابت", null, null, null, null, false));
                }
            }
        }

        ILookup<Guid, SponsorshipMember> fullOf = members.Where(m => m.Share == MemberShare.Full).ToLookup(m => m.SponsorshipId);
        var memberById = members.ToDictionary(m => m.Id);
        foreach (NeedAssignment assignment in assignments)
        {
            Sponsorship sponsorship = sponsorships[assignment.SponsorshipId];
            if (!needs.TryGetValue(assignment.NeedId, out SponsorNeed? need))
            {
                continue;
            }

            DurationUnit? unit = null;
            int every = 1;
            if (need.Kind == SponsorNeedKind.Repeating)
            {
                if (need.DurationTypeId is not { } durationId || !durations.TryGetValue(durationId, out DurationType? duration))
                {
                    continue;
                }

                unit = duration.Unit;
                every = duration.Every;
            }

            DateOnly? last = Min(Min(assignment.ToDate, need.EndDate), sponsorship.EndDate);
            List<NeedCost> own = [.. costs[need.Id]];
            foreach (DateOnly day in SponsorSchedule.Between(need.DueDate, unit, every, last, assignment.FromDate, to))
            {
                if (Paused(pauses, sponsorship.Id, day))
                {
                    continue;
                }

                SponsorshipMember? payer = sponsorship.Type == SponsorshipType.Direct
                    ? fullOf[sponsorship.Id].FirstOrDefault(m => m.IsActiveOn(day))
                    : assignment.MemberId is { } m && memberById.TryGetValue(m, out SponsorshipMember? responsible) && responsible.IsActiveOn(day)
                        ? responsible
                        : null;
                NeedCost? cost = SpnRules.CurrentRow(own, NeedCostKind.Cost, day);
                bool cashAlt = false;
                decimal amount = cost?.Amount ?? 0;
                if (need.Nature == SponsorNeedNature.Goods && payer?.PaysIn == PaysIn.Cash
                    && own.Where(c => c.Kind == NeedCostKind.CashAlternative && c.Status == ChangeStatus.Approved && c.EffectiveFrom <= day)
                        .OrderBy(c => c.EffectiveFrom).ThenBy(c => c.ProposedAtUtc).LastOrDefault() is { } alt)
                {
                    amount = alt.Amount;
                    cashAlt = true;
                }

                dues.Add(new SpnDue(
                    sponsorship.Id, payer?.Id, assignment.Id, need.Id, need.Number, assignment.FamilyId, need.BeneficiaryId, day, amount, need.TitleAr,
                    need.Nature, cashAlt ? null : cost?.Quantity, need.ItemId, need.WarehouseId, cashAlt, assignment.RecipientSupplierId));
            }
        }

        return [.. dues.OrderBy(d => d.Day).ThenBy(d => d.NeedNumber ?? "").ThenBy(d => d.AssignmentId ?? d.MemberId)];
    }

    public static decimal AmountOn(IReadOnlyList<MemberAmount> rows, DateOnly day)
    {
        MemberAmount? row = rows.Where(a => a.EffectiveFrom <= day).OrderBy(a => a.EffectiveFrom).ThenBy(a => a.CreatedAtUtc).LastOrDefault();
        return row?.Amount ?? 0;
    }

    /// <summary>A suspended sponsorship owes nothing while it is suspended: [the local day of "suspend", the local day of
    /// "resume"); a suspension with no resume (still suspended, or closed while suspended) runs on.</summary>
    private static async Task<Dictionary<Guid, List<(DateOnly From, DateOnly? To)>>> PausesAsync(
        BeneficiariesDbContext db, Guid[] sponsorshipIds, CancellationToken ct)
    {
        var events = await db.SpnEvents.AsNoTracking()
            .Where(e => e.Subject == SpnSubject.Sponsorship && e.SponsorshipId != null && sponsorshipIds.Contains(e.SponsorshipId.Value)
                && (e.Kind == "suspend" || e.Kind == "resume"))
            .OrderBy(e => e.AtUtc).ThenBy(e => e.Id).Select(e => new { SponsorshipId = e.SponsorshipId!.Value, e.Kind, e.AtUtc }).ToListAsync(ct);
        Dictionary<Guid, List<(DateOnly From, DateOnly? To)>> spans = [];
        foreach (var group in events.GroupBy(e => e.SponsorshipId))
        {
            List<(DateOnly From, DateOnly? To)> list = [];
            DateOnly? open = null;
            foreach (var e in group)
            {
                DateOnly day = OrganizationCalendar.ToLocalDate(new DateTimeOffset(DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc)));
                if (e.Kind == "suspend")
                {
                    open ??= day;
                }
                else if (open is { } from)
                {
                    list.Add((from, day));
                    open = null;
                }
            }

            if (open is { } still)
            {
                list.Add((still, null));
            }

            spans[group.Key] = list;
        }

        return spans;
    }

    private static bool Paused(Dictionary<Guid, List<(DateOnly From, DateOnly? To)>> pauses, Guid sponsorshipId, DateOnly day) =>
        pauses.TryGetValue(sponsorshipId, out List<(DateOnly From, DateOnly? To)>? spans)
        && spans.Any(p => day >= p.From && (p.To is null || day < p.To));

    private static DateOnly? Min(DateOnly? a, DateOnly? b) => a is null ? b : b is null ? a : a < b ? a : b;
}

/// <summary>A sponsor's dues covered by his approved payments, oldest due first (FIFO). <see cref="FirstUnpaid"/> is the oldest day that is
/// not paid in full.</summary>
internal sealed record SpnCoverage(
    decimal Required, decimal Paid, decimal Late, int LateCount, decimal Advance, IReadOnlyList<decimal> Covered, DateOnly? FirstUnpaid);

internal static class SpnCover
{
    /// <summary>Covers <paramref name="dues"/> (date order) with <paramref name="paid"/>. Required counts dues up to
    /// <paramref name="today"/>; a due is late when uncovered and its day + grace is before today.</summary>
    public static SpnCoverage Apply(IReadOnlyList<SpnDue> dues, decimal paid, DateOnly today, int graceDays)
    {
        decimal left = paid;
        decimal required = 0;
        decimal late = 0;
        int lateCount = 0;
        DateOnly? firstUnpaid = null;
        List<decimal> covered = new(dues.Count);
        foreach (SpnDue due in dues)
        {
            decimal take = Math.Min(left, due.Amount);
            left -= take;
            covered.Add(take);
            if (due.Day <= today)
            {
                required += due.Amount;
            }

            if (take < due.Amount)
            {
                firstUnpaid ??= due.Day;
            }

            if (take < due.Amount && due.Day.AddDays(graceDays) < today)
            {
                late += due.Amount - take;
                lateCount++;
            }
        }

        return new SpnCoverage(required, paid, late, lateCount, Math.Max(0, paid - required), covered, firstUnpaid);
    }
}

/// <summary>SPN: a fund's money, from spn rows only (approved payments in, executed / completed CASH orders out - goods come from stock).</summary>
internal static class SpnFunds
{
    private const long NamespaceTag = 0x5346; // "SF"

    public static long KeyFor(Guid fundId)
    {
        Span<byte> bytes = stackalloc byte[16];
        fundId.TryWriteBytes(bytes);
        long tail = 0;
        for (int i = 10; i < 16; i++)
        {
            tail = (tail << 8) | bytes[i];
        }

        return (NamespaceTag << 48) | tail;
    }

    /// <summary>A cash line confirmed «لم يُستلم» stays spent: the money left the pocket, and what happened to it is a matter for the
    /// delivery note, not a refund (the engine writes no money back).</summary>
    public static async Task<Dictionary<Guid, SpnFundFigures>> FiguresAsync(
        BeneficiariesDbContext db, ISponsorshipMoneyReader sponsorshipMoney, IReadOnlyCollection<Guid> fundIds, CancellationToken ct)
    {
        Guid[] ids = [.. fundIds.Distinct()];
        IQueryable<SponsorPayment> ofFunds = db.SponsorPayments.AsNoTracking().Where(p => ids.Contains(p.FundId));
        Guid[] undone = await SpnFinanceStates.UndonePaymentsAsync(sponsorshipMoney, ofFunds, ct);
        var payments = await ofFunds
            .Where(p => !undone.Contains(p.Id) && (p.Status == SponsorPaymentStatus.Approved || p.Status == SponsorPaymentStatus.Pending))
            .GroupBy(p => new { p.FundId, p.Status }).Select(g => new { g.Key.FundId, g.Key.Status, Sum = g.Sum(p => p.Amount) }).ToListAsync(ct);
        var orders = await db.DisbursementOrders.AsNoTracking()
            .Where(o => ids.Contains(o.FundId) && o.Kind == OrderKind.Cash && (o.Status == OrderStatus.Executed || o.Status == OrderStatus.Completed))
            .Select(o => new { o.Id, o.FundId, o.Total }).ToListAsync(ct);
        IReadOnlyDictionary<Guid, SponsorshipDocumentState> states = await SpnFinanceStates.ReadAsync(sponsorshipMoney, orders.Select(o => o.Id), ct);
        return ids.ToDictionary(id => id, id => new SpnFundFigures(
            payments.Where(p => p.FundId == id && p.Status == SponsorPaymentStatus.Approved).Sum(p => p.Sum),
            payments.Where(p => p.FundId == id && p.Status == SponsorPaymentStatus.Pending).Sum(p => p.Sum),
            orders.Where(o => o.FundId == id && SpnFinanceStates.IsPaid(states, o.Id)).Sum(o => o.Total),
            orders.Where(o => o.FundId == id && SpnFinanceStates.IsWaiting(states, o.Id)).Sum(o => o.Total)));
    }
}

/// <summary>Received = confirmed payments whose document wasn't undone in Finance; Pending = payments not confirmed; Spent = cash orders whose money is posted in Finance;
/// Waiting = cash orders executed and not posted yet.</summary>
internal readonly record struct SpnFundFigures(decimal Received, decimal Pending, decimal Spent, decimal Waiting);
