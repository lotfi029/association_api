using BuildingBlocks;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Settings;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using Finance.Infrastructure.Sponsorships;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Finance.Application.Features.SponsorMonth;

/// <summary>SPM (D-3, M3): one credit's state - Counted (from the balance, or its payment Approved with no approved
/// reversal), Pending (its payment Draft or PendingApproval) or Void (its payment rejected, cancelled or reversed).</summary>
internal enum CreditState : byte
{
    Counted = 1,
    Pending = 2,
    Void = 3,
}

internal sealed record CreditRow(
    Guid Id, Guid SupplierId, DateOnly Month, decimal Amount, SponsorCreditSource Source, CreditState State, Guid? TransactionId,
    string? TransactionNumber, DateOnly Date, DateTime CreatedAtUtc, bool IsCancelled, Guid FundId);

internal sealed record PaymentRow(
    Guid Id, Guid SupplierId, string Number, decimal Amount, DateOnly Date, DateTime AtUtc, TransactionStatus Status, bool Reversed, Guid FundId)
{
    public bool Counted => Status == TransactionStatus.Approved && !Reversed;

    public bool Pending => Status is TransactionStatus.Draft or TransactionStatus.PendingApproval;
}

/// <summary>
/// SPM (plan §1, §2, §6): everything the month reads need, loaded set-based in a FIXED number of queries whatever the number
/// of sponsors or the page size: the scoped Monthly sponsorships (+ amounts, pauses), the scoped credits, the scoped sponsor
/// payments, the legacy count, the grace days and the switch day. Every figure is then computed in memory by
/// <see cref="SponsorMonthRules"/> - never a per-row query (S7).
/// </summary>
internal sealed class SponsorMonthData
{
    public required List<MonthlyRow> Sponsorships { get; init; }
    public required List<CreditRow> Credits { get; init; }
    public required List<PaymentRow> Payments { get; init; }
    public required Dictionary<Guid, int> LegacyBySponsor { get; init; }
    public required Dictionary<Guid, int> GraceBySponsor { get; init; }
    public required int DefaultGrace { get; init; }
    public required int SwitchDay { get; init; }

    public ILookup<Guid, MonthlyRow> BySponsor => field ??= Sponsorships.ToLookup(s => s.SponsorSupplierId);

    public ILookup<Guid, CreditRow> CreditsBySponsor => field ??= Credits.Where(c => !c.IsCancelled).ToLookup(c => c.SupplierId);

    public ILookup<Guid, PaymentRow> PaymentsBySponsor => field ??= Payments.ToLookup(p => p.SupplierId);

    /// <summary>Computed once (RVF: the sponsors list called it per row - O(n²)).</summary>
    public IReadOnlySet<Guid> SponsorIds => field ??=
        Sponsorships.Select(s => s.SponsorSupplierId).Concat(Credits.Select(c => c.SupplierId)).Concat(Payments.Select(p => p.SupplierId)).ToHashSet();

    public decimal Required(Guid sponsor, DateOnly month) => BySponsor[sponsor].Sum(s => SponsorMonthRules.AmountIn(s.Terms, month));

    public int Households(Guid sponsor, DateOnly month) =>
        BySponsor[sponsor].Where(s => SponsorMonthRules.AmountIn(s.Terms, month) > 0).Select(s => s.FamilyId).Distinct().Count();

    public decimal Paid(Guid sponsor, DateOnly month) =>
        CreditsBySponsor[sponsor].Where(c => c.Month == month && c.State == CreditState.Counted).Sum(c => c.Amount);

    public decimal PendingCredits(Guid sponsor, DateOnly month) =>
        CreditsBySponsor[sponsor].Where(c => c.Month == month && c.State == CreditState.Pending).Sum(c => c.Amount);

    /// <summary>Balance = Σ counted sponsor payments − Σ counted credits (plan §1).</summary>
    public decimal Balance(Guid sponsor) =>
        PaymentsBySponsor[sponsor].Where(p => p.Counted).Sum(p => p.Amount)
        - CreditsBySponsor[sponsor].Where(c => c.State == CreditState.Counted).Sum(c => c.Amount);

    /// <summary>RVF: the sponsor's unpaid earlier months (<see cref="SponsorMonthRules.Arrears"/>).</summary>
    public decimal Arrears(Guid sponsor, DateOnly month)
    {
        IEnumerable<MonthlyRow> rows = BySponsor[sponsor];
        if (!rows.Any())
        {
            return 0m;
        }

        DateOnly first = rows.Min(s => s.Terms.StartMonth);
        return SponsorMonthRules.Arrears(first, month, m => Required(sponsor, m), m => Paid(sponsor, m));
    }

    /// <summary>
    /// FIX-S1: the sponsor's LATE months as of <paramref name="today"/> - the one late rule for Monthly sponsorships, read by
    /// reports R-S1, R-S2, R-S4, the finance dashboard's overdue tile and the overdue badge. A month is late when it still has
    /// a remaining (<see cref="SponsorMonthRules.Remaining"/>) and it is either before the current month (a past month is
    /// late - the «الأشهر السابقة» rule) or the current month with today past the sponsor's grace day (the pill's «Late»).
    /// <c>Days</c> = today − (month start + grace), at least 0 (bucket «1-30» like a legacy installment late from today).
    /// </summary>
    public IReadOnlyList<LateMonth> LateMonths(Guid sponsor, DateOnly today)
    {
        IEnumerable<MonthlyRow> rows = BySponsor[sponsor];
        if (!rows.Any())
        {
            return [];
        }

        DateOnly cur = SponsorMonthRules.MonthOf(today);
        DateOnly m = rows.Min(s => s.Terms.StartMonth);
        if (cur.AddMonths(-SponsorMonthRules.ArrearsMaxMonths) > m)
        {
            m = cur.AddMonths(-SponsorMonthRules.ArrearsMaxMonths);
        }

        int grace = Grace(sponsor);
        List<LateMonth> late = [];
        for (; m <= cur; m = m.AddMonths(1))
        {
            decimal required = Required(sponsor, m);
            decimal paid = SponsorMonthRules.PaidCapped(required, Paid(sponsor, m));
            decimal remaining = SponsorMonthRules.Remaining(required, paid);
            if (remaining <= 0 || m == cur && today.Day <= grace)
            {
                continue;
            }

            late.Add(new LateMonth(sponsor, m, required, paid, remaining, grace, Math.Max(today.DayNumber - m.AddDays(grace).DayNumber, 0)));
        }

        return late;
    }

    /// <summary>FIX-S1: every scoped sponsor's late months (<see cref="LateMonths"/>), oldest month first.</summary>
    public IReadOnlyList<LateMonth> AllLateMonths(DateOnly today) =>
        [.. BySponsor.Select(g => g.Key).SelectMany(s => LateMonths(s, today)).OrderBy(x => x.Month).ThenBy(x => x.SponsorId)];

    /// <summary>FIX-S1: the Monthly sponsorships that count in <paramref name="month"/> for the sponsor (amount &gt; 0).</summary>
    public IReadOnlyList<MonthlyRow> Covering(Guid sponsor, DateOnly month) =>
        [.. BySponsor[sponsor].Where(s => SponsorMonthRules.AmountIn(s.Terms, month) > 0).OrderBy(s => s.Number)];

    public decimal PendingPayments(Guid sponsor) => PaymentsBySponsor[sponsor].Where(p => p.Pending).Sum(p => p.Amount);

    public DateOnly? LastPayment(Guid sponsor) =>
        PaymentsBySponsor[sponsor].Where(p => p.Counted).Select(p => (DateOnly?)p.Date).DefaultIfEmpty(null).Max();

    public int Grace(Guid sponsor) => GraceBySponsor.TryGetValue(sponsor, out int g) ? g : DefaultGrace;

    /// <summary>Plan §2 for ONE sponsor: his own remaining of the current month decides.</summary>
    public ShownMonth ShownFor(Guid sponsor, DateOnly today)
    {
        DateOnly cur = SponsorMonthRules.MonthOf(today);
        return SponsorMonthRules.Shown(today, SwitchDay, SponsorMonthRules.Remaining(Required(sponsor, cur), Paid(sponsor, cur)));
    }

    /// <summary>One sponsor in <paramref name="month"/> (his own shown month when null).</summary>
    public SponsorMonthRow Row(Guid sponsor, SponsorRef who, DateOnly? month, DateOnly today)
    {
        ShownMonth shown = ShownFor(sponsor, today);
        DateOnly m = month is DateOnly asked ? SponsorMonthRules.MonthOf(asked) : shown.Month;
        string kind = month is null ? shown.Kind.ToString() : m == shown.Month ? shown.Kind.ToString() : "Manual";
        decimal required = Required(sponsor, m);
        decimal paid = Paid(sponsor, m);
        decimal pending = PendingCredits(sponsor, m);
        int grace = Grace(sponsor);
        string status = SponsorMonthRules.Status(required, paid, m, today, grace);
        return new SponsorMonthRow(
            sponsor, who.NameAr, who.SupplierType, who.Phone, who.IsActive, m, SponsorMonthRules.MonthAr(m), kind,
            kind == "Manual" ? $"عرض يدوي لشهر {SponsorMonthRules.MonthAr(m)}" : shown.ReasonAr,
            kind == nameof(ShownMonthKind.Next) ? SponsorMonthRules.MonthAr(SponsorMonthRules.MonthOf(today)) : null,
            required, Households(sponsor, m), paid, pending, SponsorMonthRules.Remaining(required, paid),
            SponsorMonthRules.Available(required, paid, pending), Balance(sponsor), PendingPayments(sponsor), LastPayment(sponsor),
            status, SponsorMonthRules.StatusAr(status), required <= 0 ? 0m : Math.Round(Math.Min(paid, required) / required * 100m, 0),
            grace, BySponsor[sponsor].Count(), LegacyBySponsor.GetValueOrDefault(sponsor), Arrears(sponsor, m));
    }

    public static async Task<SponsorMonthData> LoadAsync(
        FinanceDbContext db, IFundContext fundContext, Guid? fundId, Guid? supplierId, CancellationToken ct,
        IReadOnlyCollection<Guid>? supplierIds = null)
    {
        Guid[]? some = supplierIds is null ? null : [.. supplierIds];
        IQueryable<Sponsorship> sponsorships = db.Sponsorships.ApplyFundScope(fundContext)
            .Where(s => (fundId == null || s.FundId == fundId) && (supplierId == null || s.SponsorSupplierId == supplierId)
                && (some == null || some.Contains(s.SponsorSupplierId)));
        List<MonthlyRow> monthly = await MonthlyTermsLoader.LoadAsync(db, sponsorships, ct);

        Guid[] funds = [.. fundContext.AccessibleFundIds];
        bool all = fundContext.HasAllFunds;
        var credits = await (
            from c in db.SponsorMonthCredits.AsNoTracking()
            where (all || funds.Contains(c.FundId)) && (fundId == null || c.FundId == fundId) && (supplierId == null || c.SupplierId == supplierId)
                && (some == null || some.Contains(c.SupplierId))
            join t in db.FinancialTransactions.AsNoTracking() on c.TransactionId equals t.Id into tj
            from t in tj.DefaultIfEmpty()
            select new
            {
                c.Id,
                c.SupplierId,
                c.Month,
                c.Amount,
                c.Source,
                c.TransactionId,
                c.IsCancelled,
                c.CreatedAtUtc,
                c.FundId,
                TxStatus = t == null ? (TransactionStatus?)null : t.Status,
                TxNumber = t!.Number,
                TxDate = t == null ? (DateOnly?)null : t.Date,
                Reversed = t != null && db.FinancialTransactions.Any(r => r.ReversesTransactionId == t.Id && r.Status == TransactionStatus.Approved),
            }).ToListAsync(ct);

        var payments = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.IsSponsorPayment && t.Type == TransactionType.Income && t.SourceSupplierId != null
                && (fundId == null || t.FundId == fundId) && (supplierId == null || t.SourceSupplierId == supplierId)
                && (some == null || some.Contains(t.SourceSupplierId!.Value)))
            .Select(t => new
            {
                t.Id,
                Supplier = t.SourceSupplierId!.Value,
                t.Number,
                t.Amount,
                t.Date,
                t.CreatedAtUtc,
                t.Status,
                t.FundId,
                Reversed = db.FinancialTransactions.Any(r => r.ReversesTransactionId == t.Id && r.Status == TransactionStatus.Approved),
            }).ToListAsync(ct);

        Dictionary<Guid, int> legacy = await sponsorships.AsNoTracking()
            .Where(s => s.Model == SponsorshipModel.Legacy && (s.Status == SponsorshipStatus.Active || s.Status == SponsorshipStatus.Suspended))
            .GroupBy(s => s.SponsorSupplierId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        Dictionary<Guid, int> grace = await db.SponsorSettings.AsNoTracking()
            .Where(x => (supplierId == null || x.SupplierId == supplierId) && (some == null || some.Contains(x.SupplierId)))
            .ToDictionaryAsync(x => x.SupplierId, x => x.GraceDays, ct);
        int defaultGrace = await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.SponsorshipGraceDays, 0, ct);
        int switchDay = Math.Clamp(
            await FinanceSettingsReader.GetIntAsync(db, FinanceSettingKeys.SponsorshipMonthSwitchDay, SponsorMonthRules.DefaultSwitchDay, ct), 1, 28);

        return new SponsorMonthData
        {
            Sponsorships = monthly,
            Credits = [.. credits.Select(c => new CreditRow(
                c.Id, c.SupplierId, c.Month, c.Amount, c.Source,
                c.Source != SponsorCreditSource.Payment ? CreditState.Counted
                    : c.TxStatus == TransactionStatus.Approved && !c.Reversed ? CreditState.Counted
                    : c.TxStatus is TransactionStatus.Draft or TransactionStatus.PendingApproval ? CreditState.Pending
                    : CreditState.Void,
                c.TransactionId, c.TxNumber, c.TxDate ?? OrganizationCalendar.ToLocalDate(new DateTimeOffset(c.CreatedAtUtc, TimeSpan.Zero)),
                c.CreatedAtUtc, c.IsCancelled, c.FundId))],
            Payments = [.. payments.Select(p => new PaymentRow(p.Id, p.Supplier, p.Number, p.Amount, p.Date, p.CreatedAtUtc, p.Status, p.Reversed, p.FundId))],
            LegacyBySponsor = legacy,
            GraceBySponsor = grace,
            DefaultGrace = defaultGrace,
            SwitchDay = switchDay,
        };
    }
}

/// <summary>FIX-S1: one late sponsor-month (<see cref="SponsorMonthData.LateMonths"/>). <see cref="Paid"/> is capped at
/// <see cref="Required"/> (M5), so <see cref="Remaining"/> = required − paid.</summary>
internal sealed record LateMonth(Guid SponsorId, DateOnly Month, decimal Required, decimal Paid, decimal Remaining, int Grace, int Days);

/// <summary>SPM: the sponsor fields every month row shows (from Suppliers).</summary>
internal sealed record SponsorRef(Guid Id, string NameAr, string SupplierType, string? Phone, bool IsActive)
{
    public static async Task<Dictionary<Guid, SponsorRef>> LoadAsync(ISupplierDirectory suppliers, IEnumerable<Guid> ids, CancellationToken ct)
    {
        Guid[] wanted = [.. ids.Distinct()];
        if (wanted.Length == 0)
        {
            return [];
        }

        IReadOnlyList<SupplierRef> refs = await suppliers.GetAsync(wanted, ct);
        var phones = (await suppliers.GetContactsAsync(wanted, ct)).ToDictionary(c => c.Id, c => c.Phone);
        return refs.ToDictionary(r => r.Id, r => new SponsorRef(r.Id, r.NameAr, r.SupplierType, phones.GetValueOrDefault(r.Id), r.IsActive));
    }
}

/// <summary>SPM (D-11, S4): "today" for the month reads - the organisation's local date, or (Development only) the
/// <c>?today=</c> the endpoint passed through to prove the switch day.</summary>
internal static class MonthClock
{
    public static DateOnly Today(TimeProvider clock, DateOnly? overrideToday) => overrideToday ?? OrganizationCalendar.Today(clock);
}
