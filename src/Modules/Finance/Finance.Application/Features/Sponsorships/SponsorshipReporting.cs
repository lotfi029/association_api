using BuildingBlocks;
using Finance.Application.Features.Reports;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Sponsorships;

/// <summary>
/// BS-A9 (P3): THE status predicate behind the sponsorship dashboard and reports R-S1, R-S2 and R-S4 - quoted once, used
/// everywhere.
/// <list type="bullet">
/// <item><b>Owed</b> (required, collected, late): Open installments of sponsorships that are Active, Suspended or Cancelled.
/// A Suspended sponsorship keeps the rows before its suspension Open (still owed); a Cancelled one keeps its started unpaid rows
/// Open (C1b). Suspended, Cancelled and Waived INSTALLMENTS are out by their own state. Draft sponsorships have no rows;
/// Completed ones only Paid or Waived rows.</item>
/// <item><b>Advance</b>: paid on Open rows whose period has not started, of ACTIVE sponsorships only.</item>
/// </list>
/// </summary>
internal static class SponsorshipOwed
{
    /// <summary>The sponsorships whose Open installments are owed, in the caller's fund scope (or one fund).</summary>
    public static IQueryable<Sponsorship> Query(FinanceDbContext db, IFundContext fundContext, Guid? fundId) =>
        db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext)
            // RVF (H4): installments are the legacy model only - a sponsorship converted to monthly keeps its old Open rows
            // (BR-007), and they must never read as owed or late.
            .Where(s => s.Model == SponsorshipModel.Legacy)
            .Where(s => s.Status == SponsorshipStatus.Active || s.Status == SponsorshipStatus.Suspended || s.Status == SponsorshipStatus.Cancelled)
            .Where(s => fundId == null || s.FundId == fundId);
}

/// <summary>BS-A9: the calendar months and the date range of the dashboard and R-S1 - defaults 1 January of this year →
/// today; at most <see cref="MaxMonths"/> months (P4, one cap for both).</summary>
internal static class SponsorshipRanges
{
    public const int MaxMonths = 120;

    public static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);

    public static DateOnly MonthEnd(DateOnly d) => MonthStart(d).AddMonths(1).AddDays(-1);

    public static Result<DateRange> Resolve(DateOnly? from, DateOnly? to, DateOnly today)
    {
        DateOnly f = from ?? new DateOnly(today.Year, 1, 1);
        DateOnly t = to ?? today;
        if (f > t)
        {
            return Result.Failure<DateRange>(FinanceReportErrors.RangeInvalid);
        }

        int months = t.Year * 12 + t.Month - (f.Year * 12 + f.Month) + 1;
        return months > MaxMonths ? Result.Failure<DateRange>(FinanceReportErrors.RangeTooLong) : Result.Success(new DateRange(f, t));
    }
}

/// <summary>
/// BS-A9 (§1): the money side, by document date, set-based - four grouped queries, one per kind, whatever the row count:
/// collected = approved incomes carrying a sponsorship, minus approved reversals of such incomes; paid out = approved
/// expenses whose payee beneficiary has at least one non-Draft sponsorship (any fund - the owner's BS-A5 definition), minus
/// approved reversals of such expenses. Each reversal counts on its own date. Fund-scoped (or one fund).
/// </summary>
internal sealed class SponsorshipMoney(Dictionary<DateOnly, decimal> collected, Dictionary<DateOnly, decimal> paidOut)
{
    public decimal Collected(DateOnly from, DateOnly to) => collected.Where(x => x.Key >= from && x.Key <= to).Sum(x => x.Value);

    public decimal PaidOut(DateOnly from, DateOnly to) => paidOut.Where(x => x.Key >= from && x.Key <= to).Sum(x => x.Value);

    public static async Task<SponsorshipMoney> LoadAsync(
        FinanceDbContext db, IFundContext fundContext, Guid? fundId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        IQueryable<FinancialTransaction> all = db.FinancialTransactions.AsNoTracking();
        IQueryable<FinancialTransaction> approved = all.ApplyFundScope(fundContext)
            .Where(t => t.Status == TransactionStatus.Approved && t.Date >= from && t.Date <= to)
            .Where(t => fundId == null || t.FundId == fundId);
        IQueryable<Guid> sponsored = db.Sponsorships.AsNoTracking().Where(s => s.Status != SponsorshipStatus.Draft).Select(s => s.FamilyId);

        // FIX-S1: a Monthly sponsor payment carries no SponsorshipId (SPM D-2) - it is collected money too (IsSponsorPayment).
        Dictionary<DateOnly, decimal> income = await ByDateAsync(
            approved.Where(t => t.Type == TransactionType.Income && (t.SponsorshipId != null || t.IsSponsorPayment)), ct);
        Dictionary<DateOnly, decimal> incomeReversed = await ByDateAsync(
            approved.Where(t => t.Type == TransactionType.Reversal
                && all.Any(o => o.Id == t.ReversesTransactionId && o.Type == TransactionType.Income && (o.SponsorshipId != null || o.IsSponsorPayment))), ct);
        Dictionary<DateOnly, decimal> expense = await ByDateAsync(
            approved.Where(t => t.Type == TransactionType.Expense && t.PayeeFamilyId != null && sponsored.Contains(t.PayeeFamilyId.Value)), ct);
        Dictionary<DateOnly, decimal> expenseReversed = await ByDateAsync(
            approved.Where(t => t.Type == TransactionType.Reversal
                && all.Any(o => o.Id == t.ReversesTransactionId && o.Type == TransactionType.Expense && o.PayeeFamilyId != null
                    && sponsored.Contains(o.PayeeFamilyId.Value))), ct);
        return new SponsorshipMoney(Net(income, incomeReversed), Net(expense, expenseReversed));
    }

    private static async Task<Dictionary<DateOnly, decimal>> ByDateAsync(IQueryable<FinancialTransaction> query, CancellationToken ct) =>
        await query.GroupBy(t => t.Date).Select(g => new { g.Key, Amount = g.Sum(t => t.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);

    private static Dictionary<DateOnly, decimal> Net(Dictionary<DateOnly, decimal> plus, Dictionary<DateOnly, decimal> minus)
    {
        Dictionary<DateOnly, decimal> net = new(plus);
        foreach ((DateOnly date, decimal amount) in minus)
        {
            net[date] = net.GetValueOrDefault(date) - amount;
        }

        return net;
    }
}

/// <summary>BS-A9: what <see cref="SponsorDueBuilder"/> produces - every sponsor's row (unfiltered, sorted by
/// <c>TotalDue</c>) and the month's totals over the same rows.</summary>
internal sealed record SponsorDueResult(
    IReadOnlyList<SponsorDueRow> Rows, decimal Required, decimal Collected, int Sponsorships, int Sponsors, decimal LateEarlier)
{
    /// <summary>RD2 (redesign v2): the sponsors with ANY late installment (this month's included) - the sponsors list's
    /// «متأخرات» facet value, from the same late rule (<see cref="OverdueInstallments"/>).</summary>
    public IReadOnlySet<Guid> LateSponsors { get; init; } = new HashSet<Guid>();
}

/// <summary>
/// BS-A9 (D3, D6): the ONE place that builds the sponsors' "what is owed this month" rows - the dashboard takes the first 20
/// owing ones, R-S2 pages all of them, so the two can never disagree. Set-based, a fixed number of queries: one grouped
/// query over the month's installments (and the Active sponsorships' advance), the late rule's three
/// (<see cref="OverdueInstallments.LoadAsync"/> - <see cref="SponsorshipTotalsCalculator.IsOverdue"/>, nothing re-spelled),
/// one for the last payment dates, and one <see cref="ISupplierDirectory.GetContactsAsync"/> call for names and phones.
/// </summary>
internal static class SponsorDueBuilder
{
    public static async Task<SponsorDueResult> BuildAsync(
        FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, Guid? fundId, DateOnly monthStart, DateOnly today,
        CancellationToken ct)
    {
        DateOnly monthEnd = SponsorshipRanges.MonthEnd(monthStart);
        IQueryable<Sponsorship> owed = SponsorshipOwed.Query(db, fundContext, fundId);
        var grouped = await (
                from i in db.SponsorshipInstallments.AsNoTracking()
                join s in owed on i.SponsorshipId equals s.Id
                where i.State == InstallmentState.Open
                    && (i.DueDate >= monthStart && i.DueDate <= monthEnd
                        || i.PeriodStart > today && i.PaidAmount > 0 && s.Status == SponsorshipStatus.Active)
                group new { i.DueDate, i.PeriodStart, i.ExpectedAmount, i.PaidAmount, s.Status } by new { s.SponsorSupplierId, i.SponsorshipId } into g
                select new
                {
                    g.Key.SponsorSupplierId,
                    g.Key.SponsorshipId,
                    Required = g.Sum(x => x.DueDate >= monthStart && x.DueDate <= monthEnd ? x.ExpectedAmount : 0m),
                    Paid = g.Sum(x => x.DueDate >= monthStart && x.DueDate <= monthEnd ? x.PaidAmount : 0m),
                    DueRows = g.Count(x => x.DueDate >= monthStart && x.DueDate <= monthEnd),
                    Advance = g.Sum(x => x.PeriodStart > today && x.Status == SponsorshipStatus.Active ? x.PaidAmount : 0m),
                })
            .ToListAsync(ct);

        List<(Sponsorship Sponsorship, SponsorshipInstallment Installment, int Grace, int Days)> allLate =
            await OverdueInstallments.LoadAsync(db, fundContext, today, null, fundId, ct);
        List<(Sponsorship Sponsorship, SponsorshipInstallment Installment, int Grace, int Days)> late =
            [.. allLate.Where(x => x.Installment.DueDate < monthStart)];

        HashSet<Guid> sponsorIds = [.. grouped.Select(x => x.SponsorSupplierId), .. late.Select(x => x.Sponsorship.SponsorSupplierId)];
        Guid?[] lookup = [.. sponsorIds.Select(id => (Guid?)id)];
        Dictionary<Guid, DateOnly> lastPayment = sponsorIds.Count == 0
            ? []
            : await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
                .Where(t => t.Status == TransactionStatus.Approved && t.Type == TransactionType.Income && t.SponsorshipId != null
                    && t.ReversedByTransactionId == null && (fundId == null || t.FundId == fundId) && lookup.Contains(t.SourceSupplierId))
                .GroupBy(t => t.SourceSupplierId!.Value)
                .Select(g => new { g.Key, Last = g.Max(t => t.Date) })
                .ToDictionaryAsync(x => x.Key, x => x.Last, ct);
        var contacts = (await suppliers.GetContactsAsync([.. sponsorIds], ct)).ToDictionary(x => x.Id);

        List<SponsorDueRow> rows = [.. sponsorIds
            .Select(id =>
            {
                var mine = grouped.Where(x => x.SponsorSupplierId == id).ToList();
                var myLate = late.Where(x => x.Sponsorship.SponsorSupplierId == id).ToList();
                decimal required = mine.Sum(x => x.Required);
                decimal paid = mine.Sum(x => x.Paid);
                decimal lateEarlier = myLate.Sum(x => x.Installment.ExpectedAmount - x.Installment.PaidAmount);
                int sponsorships = mine.Where(x => x.DueRows > 0).Select(x => x.SponsorshipId)
                    .Union(myLate.Select(x => x.Sponsorship.Id)).Count();
                SupplierContactRef? contact = contacts.GetValueOrDefault(id);
                return new SponsorDueRow(
                    id, contact?.NameAr ?? string.Empty, contact?.Phone, sponsorships, required, paid, required - paid, lateEarlier,
                    required - paid + lateEarlier, mine.Sum(x => x.Advance), lastPayment.TryGetValue(id, out DateOnly last) ? last : null,
                    contact?.Email);
            })
            .OrderByDescending(r => r.TotalDue).ThenBy(r => r.SponsorNameAr).ThenBy(r => r.SponsorSupplierId)];

        return new SponsorDueResult(
            rows, grouped.Sum(x => x.Required), grouped.Sum(x => x.Paid), grouped.Count(x => x.DueRows > 0),
            grouped.Where(x => x.DueRows > 0).Select(x => x.SponsorSupplierId).Distinct().Count(), late.Sum(x => x.Installment.ExpectedAmount - x.Installment.PaidAmount))
        {
            LateSponsors = allLate.Select(x => x.Sponsorship.SponsorSupplierId).ToHashSet(),
        };
    }
}
