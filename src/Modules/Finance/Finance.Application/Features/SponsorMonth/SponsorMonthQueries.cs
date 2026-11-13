using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Application.Features.Sponsorships;
using Finance.Contracts;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Errors;
using Finance.Domain.Sponsorships;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Sponsorships;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.SponsorMonth;

internal static class SponsorMonthAccess
{
    /// <summary>M6/S8: lines under a sensitive root need Members.Health.</summary>
    public static bool Health(ICurrentUser user) => user.HasPermission(BeneficiariesPermissions.Members.Health);
}

/// <summary>SPM (plan §2, §4.1): the «لوحة الكفالات» header + KPIs. Finance.Sponsorships.View; money fund-scoped (or the
/// one fund asked), households org-wide following the Health rule (S8).</summary>
internal sealed class GetSponsorMonthDashboardHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, IFamilySponsorshipReader families,
    ISponsorshipNeedDirectory needs, TimeProvider clock) : IQueryHandler<GetSponsorMonthDashboardQuery, SponsorMonthDashboard>
{
    public async Task<Result<SponsorMonthDashboard>> HandleAsync(GetSponsorMonthDashboardQuery query, CancellationToken ct = default)
    {
        // RVF-LOW (A3): a fund outside the caller's scope is a 404, like the legacy dashboard - never a page of zeros.
        if (query.FundId is Guid fundId)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return scope.Error;
            }
        }

        SponsorMonthData data = await SponsorMonthData.LoadAsync(db, fundContext, query.FundId, null, ct);
        DateOnly today = MonthClock.Today(clock, query.Today);
        DateOnly cur = SponsorMonthRules.MonthOf(today);
        List<Guid> sponsors = [.. data.SponsorIds];
        decimal remainingCur = sponsors.Sum(s => SponsorMonthRules.Remaining(data.Required(s, cur), data.Paid(s, cur)));
        ShownMonth shown = SponsorMonthRules.Shown(today, data.SwitchDay, remainingCur);
        DateOnly m = query.Month is DateOnly asked ? SponsorMonthRules.MonthOf(asked) : shown.Month;
        string kind = query.Month is null || m == shown.Month ? shown.Kind.ToString() : "Manual";

        decimal required = 0, paid = 0, remaining = 0, balances = 0, pending = 0, arrears = 0;
        int sponsorCount = 0, withArrears = 0;
        foreach (Guid s in sponsors)
        {
            decimal r = data.Required(s, m);
            decimal p = data.Paid(s, m);
            required += r;
            paid += SponsorMonthRules.PaidCapped(r, p);
            remaining += SponsorMonthRules.Remaining(r, p);
            balances += Math.Max(data.Balance(s), 0m);
            pending += data.PendingPayments(s);
            sponsorCount += r > 0 ? 1 : 0;
            decimal a = data.Arrears(s, m); // RVF: unpaid earlier months, carried forward
            arrears += a;
            withArrears += a > 0 ? 1 : 0;
        }

        bool health = SponsorMonthAccess.Health(currentUser);
        HashSet<Guid> active = [.. await families.ActiveForFamiliesAsync(null, m, ct)];
        IReadOnlyList<Guid> withNeeds = await needs.GetHouseholdsWithNeedsAsync(health, ct);
        int waiting = await needs.CountWaitingAsync(health, ct);
        return new SponsorMonthDashboard(
            m, SponsorMonthRules.MonthAr(m), kind, shown.ReasonAr, shown.Month, SponsorMonthRules.MonthAr(shown.Month), shown.ReasonAr,
            data.SwitchDay, required, paid, balances, paid + balances, remaining, pending,
            required <= 0 ? 0m : Math.Round(paid / required * 100m, 0), sponsorCount, active.Count,
            withNeeds.Count(f => !active.Contains(f)), waiting, data.LegacyBySponsor.Values.Sum(), arrears, withArrears);
    }
}

/// <summary>SPM (UI spec §2.5, §3): the «الكفلاء» cards/table - every sponsor with a Monthly sponsorship, a payment or a
/// credit in scope, each in his own shown month unless a month is asked. Bare array + X-Total-Count (the endpoint).</summary>
internal sealed class GetSponsorMonthRowsHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, TimeProvider clock)
    : IQueryHandler<GetSponsorMonthRowsQuery, (IReadOnlyList<SponsorMonthRow> Items, int Total)>
{
    public async Task<Result<(IReadOnlyList<SponsorMonthRow> Items, int Total)>> HandleAsync(GetSponsorMonthRowsQuery query, CancellationToken ct = default)
    {
        SponsorMonthData data = await SponsorMonthData.LoadAsync(db, fundContext, query.FundId, null, ct);
        DateOnly today = MonthClock.Today(clock, query.Today);
        Dictionary<Guid, SponsorRef> refs = await SponsorRef.LoadAsync(suppliers, data.SponsorIds, ct);
        IEnumerable<SponsorMonthRow> rows = refs.Values.Select(r => data.Row(r.Id, r, query.Month, today));

        string? search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            string digits = new([.. search.Where(char.IsAsciiDigit)]);
            rows = rows.Where(r => r.NameAr.Contains(search, StringComparison.OrdinalIgnoreCase)
                || digits.Length > 0 && r.Phone is not null && new string([.. r.Phone.Where(char.IsAsciiDigit)]).Contains(digits));
        }

        rows = query.Status switch
        {
            "Paid" => rows.Where(r => r.Status == "Paid"),
            "Partial" => rows.Where(r => r.Status == "Partial"),
            "Unpaid" => rows.Where(r => r.Status is "Unpaid" or "Late"),
            _ => rows,
        };
        rows = query.Sort switch
        {
            "required" => rows.OrderByDescending(r => r.Required).ThenBy(r => r.NameAr, StringComparer.Ordinal).ThenBy(r => r.SupplierId),
            "name" => rows.OrderBy(r => r.NameAr, StringComparer.Ordinal).ThenBy(r => r.SupplierId),
            _ => rows.OrderByDescending(r => r.Remaining).ThenByDescending(r => r.Required).ThenBy(r => r.NameAr, StringComparer.Ordinal)
                .ThenBy(r => r.SupplierId),
        };
        List<SponsorMonthRow> all = [.. rows];
        int size = Math.Clamp(query.PageSize, 1, 200);
        int page = Math.Max(query.Page, 1);
        return (all.Skip((page - 1) * size).Take(size).ToList(), all.Count);
    }
}

/// <summary>SPM (UI spec §4, plan §4.2 «الشهر»): one sponsor in a month - figures, the households he covers, the month's
/// credits. Finance.Sponsorships.View, fund-scoped.</summary>
internal sealed class GetSponsorMonthHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IFamilyDirectory families,
    ISponsorshipNeedDirectory needs, TimeProvider clock) : IQueryHandler<GetSponsorMonthQuery, SponsorMonthDetail>
{
    public async Task<Result<SponsorMonthDetail>> HandleAsync(GetSponsorMonthQuery query, CancellationToken ct = default)
    {
        Dictionary<Guid, SponsorRef> refs = await SponsorRef.LoadAsync(suppliers, [query.SupplierId], ct);
        if (!refs.TryGetValue(query.SupplierId, out SponsorRef? who))
        {
            return Result.Failure<SponsorMonthDetail>(SponsorshipErrors.SponsorNotFound);
        }

        SponsorMonthData data = await SponsorMonthData.LoadAsync(db, fundContext, null, query.SupplierId, ct);
        DateOnly today = MonthClock.Today(clock, query.Today);
        SponsorMonthRow row = data.Row(who.Id, who, query.Month, today);
        DateOnly m = row.Month;

        List<MonthlyRow> covering = [.. data.BySponsor[who.Id].Where(s => SponsorMonthRules.AmountIn(s.Terms, m) > 0)];
        var fam = (await families.GetAsync([.. covering.Select(s => s.FamilyId).Distinct()], ct)).ToDictionary(f => f.Id);
        var people = (await families.GetBeneficiariesByIdAsync(
            [.. covering.Where(s => s.BeneficiaryId is not null).Select(s => s.BeneficiaryId!.Value).Distinct()], ct)).ToDictionary(b => b.Id);
        var lines = (await needs.GetAsync(
            [.. covering.Where(s => s.NeedLineId is not null).Select(s => s.NeedLineId!.Value).Distinct()], SponsorMonthAccess.Health(currentUser), ct))
            .ToDictionary(l => l.Id);
        List<SponsorMonthHousehold> households = [.. covering.OrderBy(s => s.Number).Select(s =>
        {
            FamilyRef? f = fam.GetValueOrDefault(s.FamilyId);
            SponsorshipNeedLine? line = s.NeedLineId is Guid lid ? lines.GetValueOrDefault(lid) : null;
            return new SponsorMonthHousehold(
                s.Id, s.Number, s.FamilyId, f?.Number ?? "", f?.FullNameAr ?? "", s.BeneficiaryId,
                s.BeneficiaryId is Guid b ? people.GetValueOrDefault(b)?.FullNameAr : null, line?.Id, line?.CategoryNameAr, line?.MonthlyAmount,
                SponsorMonthRules.AmountIn(s.Terms, m), s.Status.ToString());
        })];
        List<SponsorMonthCreditItem> credits = [.. data.CreditsBySponsor[who.Id].Where(c => c.Month == m && c.State != CreditState.Void)
            .OrderBy(c => c.CreatedAtUtc).Select(Item)];
        return new SponsorMonthDetail(row, households, credits);
    }

    public static SponsorMonthCreditItem Item(CreditRow c) => new(
        c.Id, c.Month, c.Amount, c.Source.ToString(), c.State.ToString(), c.TransactionId, c.TransactionNumber, c.Date, c.CreatedAtUtc);
}

/// <summary>SPM (plan §4.2 «الأشهر السابقة»): the <c>take</c> months before the current one, newest first. A past month with
/// nothing paid is «لم يدفع · متأخر».</summary>
internal sealed class GetSponsorPastMonthsHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider clock)
    : IQueryHandler<GetSponsorPastMonthsQuery, IReadOnlyList<SponsorPastMonth>>
{
    public async Task<Result<IReadOnlyList<SponsorPastMonth>>> HandleAsync(GetSponsorPastMonthsQuery query, CancellationToken ct = default)
    {
        SponsorMonthData data = await SponsorMonthData.LoadAsync(db, fundContext, null, query.SupplierId, ct);
        DateOnly cur = SponsorMonthRules.MonthOf(MonthClock.Today(clock, query.Today));
        int take = Math.Clamp(query.Take, 1, 60);
        List<SponsorPastMonth> months = [];
        for (int i = 1; i <= take; i++)
        {
            DateOnly m = cur.AddMonths(-i);
            decimal required = data.Required(query.SupplierId, m);
            decimal paid = data.Paid(query.SupplierId, m);
            string status = required > 0 && paid <= 0 ? "Late" : SponsorMonthRules.Status(required, paid, m, cur, 0);
            months.Add(new SponsorPastMonth(m, SponsorMonthRules.MonthAr(m), required, paid, SponsorMonthRules.Remaining(required, paid),
                status, SponsorMonthRules.StatusAr(status)));
        }

        return months;
    }
}

/// <summary>SPM (plan §4.2 «حركة الرصيد», F2): payments and credits with the balance after each line, newest first,
/// 1-based page. Only counted lines move the balance (D-3).</summary>
internal sealed class GetSponsorLedgerHandler(FinanceDbContext db, IFundContext fundContext)
    : IQueryHandler<GetSponsorLedgerQuery, (IReadOnlyList<SponsorLedgerLine> Items, int Total)>
{
    public async Task<Result<(IReadOnlyList<SponsorLedgerLine> Items, int Total)>> HandleAsync(GetSponsorLedgerQuery query, CancellationToken ct = default)
    {
        SponsorMonthData data = await SponsorMonthData.LoadAsync(db, fundContext, null, query.SupplierId, ct);
        var entries = data.Payments.Select(p => (At: p.AtUtc, Order: 0, Line: new SponsorLedgerLine(
                "Payment", p.Id, p.Date, p.AtUtc, p.Number, p.Amount,
                p.Reversed ? "Reversed" : p.Status.ToString() is "PendingApproval" or "Draft" ? "Pending" : p.Status.ToString(),
                null, null, 0m, false), Delta: p.Counted ? p.Amount : 0m))
            .Concat(data.Credits.Select(c => (At: c.CreatedAtUtc, Order: 1, Line: new SponsorLedgerLine(
                "Credit", c.Id, OrganizationCalendar.ToLocalDate(new DateTimeOffset(c.CreatedAtUtc, TimeSpan.Zero)), c.CreatedAtUtc,
                c.TransactionNumber, c.Amount, c.IsCancelled ? "Cancelled" : c.State.ToString(), c.Month, c.Source.ToString(), 0m,
                !c.IsCancelled && c.State != CreditState.Void), Delta: !c.IsCancelled && c.State == CreditState.Counted ? -c.Amount : 0m)))
            .OrderBy(e => e.At).ThenBy(e => e.Order).ThenBy(e => e.Line.Id).ToList();
        decimal balance = 0;
        List<SponsorLedgerLine> lines = [];
        foreach ((DateTime At, int Order, SponsorLedgerLine Line, decimal Delta) e in entries)
        {
            balance += e.Delta;
            lines.Add(e.Line with { BalanceAfter = balance });
        }

        lines.Reverse();
        int size = Math.Clamp(query.PageSize, 1, 200);
        int page = Math.Max(query.Page, 1);
        return (lines.Skip((page - 1) * size).Take(size).ToList(), lines.Count);
    }
}

/// <summary>F1: one sponsor's row of the sponsors list - the same loader, shape and money redaction.</summary>
internal sealed class GetSponsorHandler(
    FinanceDbContext db, IFundContext fundContext, ISupplierDirectory suppliers, IKitchenSponsorReader kitchen, ICurrentUser currentUser,
    TimeProvider timeProvider) : IQueryHandler<GetSponsorQuery, SponsorListItem>
{
    public async Task<Result<SponsorListItem>> HandleAsync(GetSponsorQuery query, CancellationToken ct = default)
    {
        List<SponsorListItem> rows = await SponsorsList.LoadAsync(db, fundContext, suppliers, kitchen, currentUser, timeProvider, null, ct, query.SupplierId);
        SponsorListItem? row = rows.FirstOrDefault(r => r.Id == query.SupplierId);
        return row is null ? Result.Failure<SponsorListItem>(SponsorshipErrors.SponsorNotFound) : row;
    }
}

/// <summary>SPM (UI spec §6): Waiting sponsorship need lines (urgent first, then the longest waiting) with this month's
/// coverage. Finance.Sponsorships.View; without Health a sensitive line is never listed (M6).</summary>
internal sealed class GetWaitingSponsorshipNeedsHandler(
    ICurrentUser currentUser, ISponsorshipNeedDirectory needs, IFamilySponsorshipReader families, TimeProvider clock)
    : IQueryHandler<GetWaitingSponsorshipNeedsQuery, (IReadOnlyList<WaitingSponsorshipNeed> Items, int Total)>
{
    public async Task<Result<(IReadOnlyList<WaitingSponsorshipNeed> Items, int Total)>> HandleAsync(
        GetWaitingSponsorshipNeedsQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(clock);
        (IReadOnlyList<SponsorshipNeedLine> items, int total) = await needs.GetWaitingAsync(
            Math.Max(query.Page, 1), Math.Clamp(query.PageSize, 1, 200), SponsorMonthAccess.Health(currentUser), ct);
        IReadOnlyDictionary<Guid, IReadOnlyList<LinkedSponsorship>> coverage =
            await families.CoverageAsync([.. items.Select(i => i.Id)], SponsorMonthRules.MonthOf(today), ct);
        return (items.Select(l =>
        {
            decimal covered = (coverage.GetValueOrDefault(l.Id) ?? []).Where(s => s.ActiveInMonth).Sum(s => s.MonthlyAmount);
            return new WaitingSponsorshipNeed(
                l.Id, l.FamilyId, l.FamilyNumber, l.FamilyNameAr, l.BeneficiaryId, l.BeneficiaryNameAr, l.CategoryId, l.CategoryNameAr,
                l.MonthlyAmount, covered, Math.Max(l.MonthlyAmount - covered, 0m), l.Priority, Math.Max(today.DayNumber - l.StatusDate.DayNumber, 0),
                l.StatusDate);
        }).ToList(), total);
    }
}

/// <summary>SPM (plan §3.2): a household's «بنود كفالة» with this month's coverage, Finance-gated (M6 Health rule).</summary>
internal sealed class GetFamilySponsorshipLinesHandler(
    ICurrentUser currentUser, ISponsorshipNeedDirectory needs, IFamilySponsorshipReader families, TimeProvider clock)
    : IQueryHandler<GetFamilySponsorshipLinesQuery, IReadOnlyList<FamilySponsorshipLine>>
{
    public async Task<Result<IReadOnlyList<FamilySponsorshipLine>>> HandleAsync(GetFamilySponsorshipLinesQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<SponsorshipNeedLine> lines = await needs.GetForFamilyAsync(query.FamilyId, SponsorMonthAccess.Health(currentUser), ct);
        IReadOnlyDictionary<Guid, IReadOnlyList<LinkedSponsorship>> coverage = await families.CoverageAsync(
            [.. lines.Select(l => l.Id)], SponsorMonthRules.MonthOf(OrganizationCalendar.Today(clock)), ct);
        return Result.Success<IReadOnlyList<FamilySponsorshipLine>>([.. lines.Select(l =>
        {
            decimal covered = (coverage.GetValueOrDefault(l.Id) ?? []).Where(s => s.ActiveInMonth).Sum(s => s.MonthlyAmount);
            return new FamilySponsorshipLine(
                l.Id, l.BeneficiaryId, l.BeneficiaryNameAr, l.CategoryId, l.CategoryNameAr, l.MonthlyAmount, covered,
                Math.Max(l.MonthlyAmount - covered, 0m), l.Status, l.Priority, l.StatusDate);
        })]);
    }
}

internal sealed class GetSponsorshipWaitingCountsHandler(ICurrentUser currentUser, ISponsorshipNeedDirectory needs)
    : IQueryHandler<GetSponsorshipWaitingCountsQuery, IReadOnlyDictionary<Guid, int>>
{
    public async Task<Result<IReadOnlyDictionary<Guid, int>>> HandleAsync(GetSponsorshipWaitingCountsQuery query, CancellationToken ct = default) =>
        Result.Success(await needs.WaitingCountsAsync([.. query.FamilyIds.Take(200)], SponsorMonthAccess.Health(currentUser), ct));
}

/// <summary>RVF (H2): the preview the reversal form shows. Read-only and unlocked - the approval decides again under the
/// sponsor key. The payment must be in the caller's funds (404 otherwise, the scope rule).</summary>
internal sealed class GetSponsorReversalImpactHandler(FinanceDbContext db, IFundContext fundContext)
    : IQueryHandler<GetSponsorReversalImpactQuery, SponsorReversalImpact>
{
    public async Task<Result<SponsorReversalImpact>> HandleAsync(GetSponsorReversalImpactQuery query, CancellationToken ct = default)
    {
        var payment = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.Id == query.TransactionId)
            .Select(t => new { t.Id, t.IsSponsorPayment, t.SourceSupplierId })
            .FirstOrDefaultAsync(ct);
        if (payment is null)
        {
            return TransactionErrors.NotFound;
        }

        if (!payment.IsSponsorPayment || payment.SourceSupplierId is not Guid supplierId)
        {
            return new SponsorReversalImpact(false, []);
        }

        List<SponsorMonthCredit> credits = await SponsorPaymentReversal.CreditsToCancelAsync(db, supplierId, payment.Id, tracked: false, ct);
        return new SponsorReversalImpact(true, [.. credits.Select(c => new SponsorReversalCredit(c.Id, c.Month, SponsorMonthRules.MonthAr(c.Month), c.Amount))]);
    }
}
