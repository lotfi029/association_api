using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using Finance.Application.Features.SponsorMonth;
using Finance.Application.Features.Sponsorships;
using Finance.Contracts;
using Finance.Contracts.Reports;
using Finance.Contracts.Sponsorships;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Sponsorships;
using FluentValidation;
using Hr.Contracts;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Reports;

internal sealed class GetKitchenReportValidator : AbstractValidator<GetKitchenReportQuery>
{
    public GetKitchenReportValidator()
    {
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.To).Must(d => d.Year <= 2100).WithMessage("تاريخ النهاية خارج النطاق.");
    }
}

/// <summary>
/// Finance.Reports.View - the kitchen report (FR-27) over the Kitchen system fund (404 outside scope). Funding received =
/// the fund's inter-fund transfers in; expenses by category, kitchen and season (one grouped read of the period's Expense
/// rows joined to their documents for the season); the automatic drafts still Draft/Pending and the documents needing
/// review; the fund's balance at To. With no kitchen/season filter, the expense total equals the Kitchen-fund statement's.
/// </summary>
internal sealed class GetKitchenReportHandler(
    FinanceDbContext db, IFundContext fundContext, IKitchenDirectory kitchens, IKitchenSeasonReader seasons) : IQueryHandler<GetKitchenReportQuery, KitchenReport>
{
    public async Task<Result<KitchenReport>> HandleAsync(GetKitchenReportQuery query, CancellationToken ct = default)
    {
        Fund? fund = await db.Funds.AsNoTracking().FirstOrDefaultAsync(f => f.IsSystem && f.Kind == FundKind.Kitchen, ct);
        if (fund is null || (await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fund.Id, ct)).IsFailure)
        {
            return Result.Failure<KitchenReport>(FinanceErrors.FundNotFound);
        }

        IQueryable<MoneyLedgerEntry> ledger = db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext).Where(e => e.FundId == fund.Id);
        decimal funding = await (
                from e in ledger
                where e.EntryType == LedgerEntryType.TransferIn && e.Date >= query.From && e.Date <= query.To
                join t in db.FinancialTransactions on e.TransactionId equals t.Id
                where t.IsInterFund
                select e.Amount)
            .SumAsync(a => (decimal?)a, ct) ?? 0m;

        var expenses = await (
                from e in ledger
                where e.EntryType == LedgerEntryType.Expense && e.Date >= query.From && e.Date <= query.To
                    && (query.KitchenId == null || e.KitchenId == query.KitchenId)
                join t in db.FinancialTransactions on e.TransactionId equals t.Id
                where query.SeasonId == null || t.SeasonId == query.SeasonId
                group e by new { e.CategoryId, e.KitchenId, t.SeasonId } into g
                select new { g.Key.CategoryId, g.Key.KitchenId, g.Key.SeasonId, Amount = -g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        // RV5 (FIN-F4): reversals in the period, attributed through their ORIGINAL document (its type, kitchen and season):
        // a reversed kitchen expense comes back as ReversalIn, reversed funding goes out as ReversalOut. Before, the report
        // showed a reversed 5,000 expense as spent and nothing said it had been undone.
        var reversals = await (
                from e in ledger
                where (e.EntryType == LedgerEntryType.ReversalIn || e.EntryType == LedgerEntryType.ReversalOut) && e.Date >= query.From && e.Date <= query.To
                join r in db.FinancialTransactions on e.TransactionId equals r.Id
                join o in db.FinancialTransactions on r.ReversesTransactionId equals o.Id
                where (query.KitchenId == null || o.KitchenId == query.KitchenId) && (query.SeasonId == null || o.SeasonId == query.SeasonId)
                select new { e.Amount, o.Type, o.IsInterFund })
            .ToListAsync(ct);
        decimal expenseReversed = reversals.Where(x => x.Type == TransactionType.Expense).Sum(x => x.Amount);
        decimal fundingReversed = -reversals.Where(x => x.Type == TransactionType.Transfer && x.IsInterFund).Sum(x => x.Amount);

        IQueryable<FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.FundId == fund.Id && (query.KitchenId == null || t.KitchenId == query.KitchenId) && (query.SeasonId == null || t.SeasonId == query.SeasonId));
        var drafts = await docs.Where(t => t.IsSystemGenerated && (t.Status == TransactionStatus.Draft || t.Status == TransactionStatus.PendingApproval))
            .GroupBy(_ => 1).Select(g => new { Count = g.Count(), Amount = g.Sum(t => t.Amount) }).FirstOrDefaultAsync(ct);
        int review = await docs.CountAsync(t => t.NeedsReview && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled, ct);
        decimal balance = await ledger.Where(e => e.Date <= query.To).SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        Dictionary<Guid, string> categories = await LedgerMath.CategoryNamesAsync(db, ct);
        Guid[] kitchenIds = [.. expenses.Where(x => x.KitchenId is not null).Select(x => x.KitchenId!.Value).Distinct()];
        Guid[] seasonIds = [.. expenses.Where(x => x.SeasonId is not null).Select(x => x.SeasonId!.Value).Distinct()];
        Dictionary<Guid, string> kitchenNames = kitchenIds.Length == 0 ? [] : (await kitchens.GetAsync(kitchenIds, ct)).ToDictionary(k => k.Id, k => k.NameAr);
        Dictionary<Guid, string> seasonNames = seasonIds.Length == 0 ? [] : (await seasons.GetAsync(seasonIds, ct)).ToDictionary(s => s.Id, s => s.NameAr);

        return Result.Success(new KitchenReport(
            fund.Id, query.From, query.To, funding, expenses.Sum(x => x.Amount),
            [.. expenses.GroupBy(x => x.CategoryId).Select(g => new CategoryAmount(g.Key, g.Key is Guid c ? categories.GetValueOrDefault(c) : null, g.Sum(x => x.Amount)))
                .OrderByDescending(x => x.Amount).ThenBy(x => x.CategoryNameAr)],
            [.. expenses.GroupBy(x => x.KitchenId).Select(g => new KitchenAmount(g.Key, g.Key is Guid k ? kitchenNames.GetValueOrDefault(k) : null, g.Sum(x => x.Amount)))
                .OrderByDescending(x => x.Amount).ThenBy(x => x.NameAr)],
            [.. expenses.GroupBy(x => x.SeasonId).Select(g => new KitchenAmount(g.Key, g.Key is Guid s ? seasonNames.GetValueOrDefault(s) : null, g.Sum(x => x.Amount)))
                .OrderByDescending(x => x.Amount).ThenBy(x => x.NameAr)],
            drafts?.Count ?? 0, drafts?.Amount ?? 0m, review, balance, expenseReversed, fundingReversed));
    }
}

internal sealed class GetSponsorshipReportValidator : AbstractValidator<GetSponsorshipReportQuery>
{
    public GetSponsorshipReportValidator()
    {
        RuleFor(q => q.GroupBy).Must(g => g is null or "sponsorship" or "sponsor" or "beneficiary")
            .WithMessage("التجميع يكون حسب الكفالة أو الكافل أو المستفيد.");
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out SponsorshipStatus _)).WithMessage("حالة الكفالة غير معروفة.");
    }
}

/// <summary>Finance.Reports.View - the sponsorships report (FR-46): per sponsorship, sponsor or beneficiary. Every figure
/// comes from <c>SponsorshipTotalsCalculator</c> through <see cref="SponsorshipReadModel"/> (one read per table for the
/// whole set); a group sums its members and recomputes the collection rate with the calculator's formula.</summary>
internal sealed class GetSponsorshipReportHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries)
    : IQueryHandler<GetSponsorshipReportQuery, SponsorshipReport>
{
    public async Task<Result<SponsorshipReport>> HandleAsync(GetSponsorshipReportQuery query, CancellationToken ct = default)
    {
        SponsorshipStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out SponsorshipStatus st) ? st : null;
        List<Sponsorship> rows = await db.Sponsorships.AsNoTracking().ApplyFundScope(fundContext)
            .Where(s => status == null || s.Status == status)
            .Where(s => query.SponsorId == null || s.SponsorSupplierId == query.SponsorId)
            .Where(s => query.FamilyId == null || s.FamilyId == query.FamilyId)
            .OrderBy(s => s.Number)
            .ToListAsync(ct);
        IReadOnlyList<SponsorshipSummary> summaries = await SponsorshipReadModel.SummariesAsync(
            db, fundContext, rows, OrganizationCalendar.Today(timeProvider), suppliers, beneficiaries, ct);

        string groupBy = query.GroupBy ?? "sponsorship";
        IEnumerable<IGrouping<(Guid Id, string Name), SponsorshipSummary>> groups = groupBy switch
        {
            "sponsor" => summaries.GroupBy(s => (s.SponsorSupplierId, s.SponsorNameAr)),
            "beneficiary" => summaries.GroupBy(s => (s.FamilyId, s.FamilyNameAr)),
            _ => summaries.GroupBy(s => (s.Id, $"{s.Number} - {s.SponsorNameAr} / {s.FamilyNameAr}")),
        };
        List<SponsorshipReportRow> result = [.. groups
            .Select(g => groupBy == "sponsorship" && g.Count() == 1
                ? Row(g.Key.Id, g.Key.Name, [.. g]) with { StartDate = g.First().StartDate, EndDate = g.First().EndDate, IsOpenEnded = g.First().IsOpenEnded }
                : Row(g.Key.Id, g.Key.Name, [.. g]))
            .OrderBy(r => r.NameAr).ThenBy(r => r.Id)];
        // RV6 (FIN-F6): the total row covers every group; only the rows are paged (optional - absent means all).
        return Result.Success(new SponsorshipReport(groupBy, Row(Guid.Empty, "الإجمالي", summaries), result.ToPagedList(query.Page, query.PageSize)));
    }

    private static SponsorshipReportRow Row(Guid id, string name, IReadOnlyCollection<SponsorshipSummary> members)
    {
        decimal due = members.Sum(m => m.Totals.DueToDate);
        decimal received = members.Sum(m => m.Totals.Received);
        return new SponsorshipReportRow(
            id, name, members.Count, members.Sum(m => m.Totals.Expected), due, received, members.Sum(m => m.Totals.Remaining),
            members.Sum(m => m.Totals.Overdue), members.Sum(m => m.Totals.OverdueCount), members.Sum(m => m.Totals.Credit),
            SponsorshipTotalsCalculator.Rate(members.Sum(m => m.Totals.PaidToDate), due))
        {
            MonthlyAmount = members.Where(m => m.Model == 2).Sum(m => m.MonthlyAmount ?? 0m),
            MonthlySponsorships = members.Count(m => m.Model == 2),
        };
    }
}

/// <summary>The late installments, ONE place for the finance dashboard, the sponsorship dashboard and reports R-S1, R-S2 and
/// R-S4: the owed set (<see cref="SponsorshipOwed"/>, P3) filtered by THE late rule
/// (<c>SponsorshipTotalsCalculator.IsOverdue</c> - started, due + the sponsor's grace on or before today, not fully paid;
/// BS-A9 D1). Three reads: the candidates (prefiltered on <c>DueDate ≤ today</c>, never a grace comparison of its own), the
/// sponsors' settings and the default grace.</summary>
internal static class OverdueInstallments
{
    public static async Task<List<(Sponsorship Sponsorship, SponsorshipInstallment Installment, int Grace, int Days)>> LoadAsync(
        FinanceDbContext db, IFundContext fundContext, DateOnly today, Guid? sponsorId, Guid? fundId, CancellationToken ct)
    {
        var candidates = await (
                from i in db.SponsorshipInstallments.AsNoTracking()
                where i.State == InstallmentState.Open && i.PaidAmount < i.ExpectedAmount && i.DueDate <= today
                join s in SponsorshipOwed.Query(db, fundContext, fundId) on i.SponsorshipId equals s.Id
                where sponsorId == null || s.SponsorSupplierId == sponsorId
                select new { s, i })
            .ToListAsync(ct);
        Guid[] sponsorIds = [.. candidates.Select(x => x.s.SponsorSupplierId).Distinct()];
        Dictionary<Guid, int> own = await db.SponsorSettings.AsNoTracking().Where(x => sponsorIds.Contains(x.SupplierId)).ToDictionaryAsync(x => x.SupplierId, x => x.GraceDays, ct);
        int defaultGrace = await SponsorshipLedger.GraceDaysForAsync(db, Guid.Empty, ct);
        return [.. candidates
            .Select(x => (x.s, x.i, Grace: own.GetValueOrDefault(x.s.SponsorSupplierId, defaultGrace)))
            .Where(x => SponsorshipTotalsCalculator.IsOverdue(x.i, x.Grace, today))
            .Select(x => (x.s, x.i, x.Grace, today.DayNumber - x.i.DueDate.AddDays(x.Grace).DayNumber))];
    }

    /// <summary>Days past due + grace; 0 (late from today, grace 0) falls in «1-30».</summary>
    public static string Bucket(int days) => days switch
    {
        <= 30 => "1-30",
        <= 60 => "31-60",
        <= 90 => "61-90",
        _ => "90+",
    };
}

/// <summary>
/// FIX-S1: THE overdue figures of the finance dashboard tile and the «الكفالات» badge (<c>fOver</c>) - the late legacy
/// installments (<see cref="OverdueInstallments"/>, their own reader) plus the late Monthly sponsor-months
/// (<see cref="SponsorMonthData.AllLateMonths"/>), fund-scoped (or one fund). A fixed number of queries.
/// </summary>
internal static class SponsorshipOverdue
{
    public static async Task<SponsorshipOverdueCount> CountAsync(FinanceDbContext db, IFundContext fundContext, DateOnly today, Guid? fundId, CancellationToken ct)
    {
        List<(Sponsorship Sponsorship, SponsorshipInstallment Installment, int Grace, int Days)> installments =
            await OverdueInstallments.LoadAsync(db, fundContext, today, null, fundId, ct);
        IReadOnlyList<LateMonth> months = (await SponsorMonthData.LoadAsync(db, fundContext, fundId, null, ct)).AllLateMonths(today);
        decimal legacy = installments.Sum(x => x.Installment.ExpectedAmount - x.Installment.PaidAmount);
        decimal monthly = months.Sum(x => x.Remaining);
        return new SponsorshipOverdueCount(installments.Count + months.Count, legacy + monthly, installments.Count, months.Count, monthly);
    }
}

/// <summary>Finance.Sponsorships.View - FIX-S1: the overdue badge's count (<see cref="SponsorshipOverdue"/>).</summary>
internal sealed class GetSponsorshipOverdueCountHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<GetSponsorshipOverdueCountQuery, SponsorshipOverdueCount>
{
    public async Task<Result<SponsorshipOverdueCount>> HandleAsync(GetSponsorshipOverdueCountQuery query, CancellationToken ct = default)
    {
        if (query.FundId is Guid fundId)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<SponsorshipOverdueCount>(scope.Error);
            }
        }

        return Result.Success(await SponsorshipOverdue.CountAsync(db, fundContext, OrganizationCalendar.Today(timeProvider), query.FundId, ct));
    }
}

/// <summary>Finance.Reports.View - overdue aging (plan §5): every overdue installment, days past due + grace, bucketed
/// 1-30 / 31-60 / 61-90 / 90+, oldest first, with bucket totals.</summary>
internal sealed class GetOverdueAgingHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers, IFamilyDirectory beneficiaries)
    : IQueryHandler<GetOverdueAgingQuery, OverdueAgingReport>
{
    public async Task<Result<OverdueAgingReport>> HandleAsync(GetOverdueAgingQuery query, CancellationToken ct = default)
    {
        if (query.FundId is Guid fundId)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<OverdueAgingReport>(scope.Error);
            }
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        List<(Sponsorship Sponsorship, SponsorshipInstallment Installment, int Grace, int Days)> overdue =
            await OverdueInstallments.LoadAsync(db, fundContext, today, query.SponsorId, query.FundId, ct);
        // FIX-S1: the late Monthly sponsor-months, each a row of its own (Model 2) beside the legacy installments.
        SponsorMonthData monthly = await SponsorMonthData.LoadAsync(db, fundContext, query.FundId, query.SponsorId, ct);
        IReadOnlyList<LateMonth> lateMonths = monthly.AllLateMonths(today);
        Dictionary<(Guid, DateOnly), IReadOnlyList<MonthlyRow>> covering = lateMonths.ToDictionary(x => (x.SponsorId, x.Month), x => monthly.Covering(x.SponsorId, x.Month));
        Guid[] sponsorIds = [.. overdue.Select(x => x.Sponsorship.SponsorSupplierId).Concat(lateMonths.Select(x => x.SponsorId)).Distinct()];
        Guid[] beneficiaryIds = [.. overdue.Select(x => x.Sponsorship.FamilyId).Concat(covering.Values.SelectMany(v => v).Select(s => s.FamilyId)).Distinct()];
        // BS-A9 (R-S4): the sponsor's name and phone in one batch call.
        var sponsors = (await suppliers.GetContactsAsync(sponsorIds, ct)).ToDictionary(x => x.Id);
        Dictionary<Guid, string> beneficiaryNames = beneficiaryIds.Length == 0 ? [] : (await beneficiaries.GetAsync(beneficiaryIds, ct)).ToDictionary(x => x.Id, x => x.FullNameAr);

        List<OverdueInstallmentRow> rows = [.. overdue
            .Select(x => new OverdueInstallmentRow(
                x.Sponsorship.Id, x.Sponsorship.Number, sponsors.GetValueOrDefault(x.Sponsorship.SponsorSupplierId)?.NameAr ?? string.Empty,
                beneficiaryNames.GetValueOrDefault(x.Sponsorship.FamilyId, string.Empty), x.Installment.SeqNo, x.Installment.DueDate, x.Grace,
                x.Days, OverdueInstallments.Bucket(x.Days), x.Installment.ExpectedAmount - x.Installment.PaidAmount,
                x.Sponsorship.SponsorSupplierId, sponsors.GetValueOrDefault(x.Sponsorship.SponsorSupplierId)?.Phone))
            .Concat(lateMonths.Select(x =>
            {
                IReadOnlyList<MonthlyRow> rowsOfMonth = covering[(x.SponsorId, x.Month)];
                return new OverdueInstallmentRow(
                    rowsOfMonth.Count == 1 ? rowsOfMonth[0].Id : Guid.Empty, string.Join("، ", rowsOfMonth.Select(s => s.Number)),
                    sponsors.GetValueOrDefault(x.SponsorId)?.NameAr ?? string.Empty,
                    string.Join("، ", rowsOfMonth.Select(s => beneficiaryNames.GetValueOrDefault(s.FamilyId, string.Empty)).Distinct()),
                    0, x.Month, x.Grace, x.Days, OverdueInstallments.Bucket(x.Days), x.Remaining, x.SponsorId,
                    sponsors.GetValueOrDefault(x.SponsorId)?.Phone, (int)SponsorshipModel.Monthly, x.Month, rowsOfMonth.Count);
            }))
            .OrderByDescending(r => r.DaysOverdue).ThenBy(r => r.SponsorshipNumber).ThenBy(r => r.SeqNo).ThenBy(r => r.SponsorSupplierId)];
        List<AgingBucket> buckets = [.. new[] { "1-30", "31-60", "61-90", "90+" }.Select(b =>
            new AgingBucket(b, rows.Count(r => r.Bucket == b), rows.Where(r => r.Bucket == b).Sum(r => r.Outstanding)))];
        // RV6 (FIN-F6): buckets, count and amount cover every overdue installment; only the rows are paged (optional).
        return Result.Success(new OverdueAgingReport(today, buckets, rows.Count, rows.Sum(r => r.Outstanding), rows.ToPagedList(query.Page, query.PageSize)));
    }
}

internal sealed class GetRegisterValidator : AbstractValidator<GetRegisterQuery>
{
    public GetRegisterValidator()
    {
        RuleFor(q => q.Type).Must(t => t is null || EnumInput.TryParseDefined(t, out TransactionType _)).WithMessage("نوع الحركة غير معروف.");
        RuleFor(q => q.Status).Must(s => s is null || EnumInput.TryParseDefined(s, out TransactionStatus _)).WithMessage("حالة الحركة غير معروفة.");
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.Page).InclusiveBetween(1, 100_000).WithMessage("رقم الصفحة غير صالح.");
        RuleFor(q => q).Must(q => q.PageSize >= 1 && q.PageSize <= (q.Export ? 5000 : 200))
            .WithName("PageSize").WithMessage("حجم الصفحة يجب أن يكون بين 1 و200 (حتى 5000 عند التصدير).");
    }
}

/// <summary>Finance.Reports.View - the register (plan §5): every document in any status, in scope, newest first, with the
/// names of who created, submitted, approved, rejected or cancelled it (one employee-directory batch per page).</summary>
internal sealed class GetRegisterHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees) : IQueryHandler<GetRegisterQuery, RegisterPage>
{
    public async Task<Result<RegisterPage>> HandleAsync(GetRegisterQuery query, CancellationToken ct = default)
    {
        TransactionType? type = query.Type is not null && EnumInput.TryParseDefined(query.Type, out TransactionType tt) ? tt : null;
        TransactionStatus? status = query.Status is not null && EnumInput.TryParseDefined(query.Status, out TransactionStatus ts) ? ts : null;
        IQueryable<FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => (query.From == null || t.Date >= query.From) && (query.To == null || t.Date <= query.To))
            .Where(t => (type == null || t.Type == type) && (status == null || t.Status == status))
            .Where(t => query.FundId == null || t.FundId == query.FundId || t.ToFundId == query.FundId)
            .Where(t => query.AccountId == null || t.AccountId == query.AccountId || t.FromAccountId == query.AccountId || t.ToAccountId == query.AccountId)
            .Where(t => (query.CategoryId == null || t.CategoryId == query.CategoryId) && (query.KitchenId == null || t.KitchenId == query.KitchenId)
                && (query.SeasonId == null || t.SeasonId == query.SeasonId));
        int total = await docs.CountAsync(ct);
        var page = await docs
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.Number)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(t => new
            {
                t,
                Fund = db.Funds.Where(f => f.Id == t.FundId).Select(f => f.NameAr).FirstOrDefault(),
                Account = db.FinancialAccounts.Where(a => a.Id == (t.AccountId ?? t.FromAccountId)).Select(a => a.NameAr).FirstOrDefault(),
                Category = db.TransactionCategories.Where(c => c.Id == t.CategoryId).Select(c => c.NameAr).FirstOrDefault(),
            })
            .ToListAsync(ct);

        Guid[] people = [.. page.SelectMany(x => new[] { x.t.CreatedBy, x.t.SubmittedBy, x.t.ApprovedBy, x.t.RejectedBy, x.t.CancelledBy })
            .Where(id => id is not null).Select(id => id!.Value).Distinct()];
        Dictionary<Guid, string> names = people.Length == 0 ? [] : (await employees.GetAsync(people, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);
        string? Name(Guid? id) => id is Guid g ? names.GetValueOrDefault(g) : null;

        return Result.Success(new RegisterPage(
            [.. page.Select(x => new RegisterRow(
                x.t.Id, x.t.Number, x.t.Type.ToString(), x.t.Status.ToString(), x.t.Date, x.t.Amount, x.Fund ?? string.Empty, x.Account, x.Category,
                x.t.IsSystemGenerated, x.t.NeedsReview, Name(x.t.CreatedBy), x.t.CreatedAtUtc, Name(x.t.SubmittedBy), x.t.SubmittedAtUtc,
                Name(x.t.ApprovedBy), x.t.ApprovedAtUtc, Name(x.t.RejectedBy), x.t.RejectedAtUtc, Name(x.t.CancelledBy), x.t.CancelledAtUtc))],
            total, query.Page, query.PageSize));
    }
}

/// <summary>Finance.Dashboard.View - plan §5: balances per fund (cash vs bank, the live <c>Balance</c>), pending approvals,
/// overdue installments (<see cref="OverdueInstallments"/>), system drafts still awaiting an account, documents needing
/// review, and active accounts not reconciled for more than 30 days (last approved as-of date, else the opening date).</summary>
internal sealed class GetFinanceDashboardHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<GetFinanceDashboardQuery, FinanceDashboard>
{
    public async Task<Result<FinanceDashboard>> HandleAsync(GetFinanceDashboardQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        var accounts = await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Select(a => new
            {
                a.Id,
                a.Number,
                a.NameAr,
                a.Type,
                a.IsActive,
                a.FundId,
                a.Balance,
                a.OpeningDate,
                LastReconciled = db.Reconciliations.Where(r => r.AccountId == a.Id && r.Status == ReconciliationStatus.Approved).Max(r => (DateOnly?)r.AsOfDate),
            })
            .OrderBy(a => a.Type).ThenBy(a => a.Number)
            .ToListAsync(ct);
        Guid[] fundIds = [.. accounts.Select(a => a.FundId).Distinct()];
        List<Fund> funds = await db.Funds.AsNoTracking().Where(f => fundIds.Contains(f.Id)).OrderBy(f => f.Kind).ThenBy(f => f.Code).ToListAsync(ct);
        List<FundBalance> byFund = [.. funds.Select(f =>
        {
            var own = accounts.Where(a => a.FundId == f.Id).ToList();
            decimal cash = own.Where(a => a.Type == AccountType.Cash).Sum(a => a.Balance);
            decimal bank = own.Where(a => a.Type == AccountType.Bank).Sum(a => a.Balance);
            return new FundBalance(f.Id, f.NameAr, f.Kind.ToString(), cash, bank, cash + bank,
                [.. own.Select(a => new AccountBalance(a.Id, a.Number, a.NameAr, a.Type.ToString(), a.IsActive, a.Balance))]);
        })];

        IQueryable<FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext);
        var counts = await docs
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Pending = g.Count(t => t.Status == TransactionStatus.PendingApproval),
                PendingAmount = g.Where(t => t.Status == TransactionStatus.PendingApproval).Sum(t => (decimal?)t.Amount) ?? 0m,
                Drafts = g.Count(t => t.IsSystemGenerated && t.Status == TransactionStatus.Draft && t.AccountId == null && t.Type == TransactionType.Expense),
                DraftsAmount = g.Where(t => t.IsSystemGenerated && t.Status == TransactionStatus.Draft && t.AccountId == null && t.Type == TransactionType.Expense)
                    .Sum(t => (decimal?)t.Amount) ?? 0m,
                Review = g.Count(t => t.NeedsReview && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled),
            })
            .FirstOrDefaultAsync(ct);
        SponsorshipOverdueCount overdue = await SponsorshipOverdue.CountAsync(db, fundContext, today, null, ct);
        DateOnly staleBefore = today.AddDays(-30);

        return Result.Success(new FinanceDashboard(
            byFund, byFund.Sum(f => f.Cash), byFund.Sum(f => f.Bank), counts?.Pending ?? 0, counts?.PendingAmount ?? 0m,
            overdue.Count, overdue.Amount, counts?.Drafts ?? 0, counts?.DraftsAmount ?? 0m,
            counts?.Review ?? 0,
            [.. accounts.Where(a => a.IsActive && (a.LastReconciled ?? a.OpeningDate) < staleBefore)
                .Select(a => new StaleAccount(a.Id, a.Number, a.NameAr, a.Type.ToString(), a.LastReconciled))],
            overdue.SponsorMonths, overdue.SponsorMonthsAmount));
    }
}

/// <summary>RV6 (FIN-F6, review decision 5): optional page/pageSize on the report rows - absent means every row.</summary>
internal sealed class GetSponsorshipReportPagingValidator : AbstractValidator<GetSponsorshipReportQuery>
{
    public GetSponsorshipReportPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}

/// <summary>RV6 (FIN-F6, review decision 5): optional page/pageSize on the aging rows - absent means every row.</summary>
internal sealed class GetOverdueAgingPagingValidator : AbstractValidator<GetOverdueAgingQuery>
{
    public GetOverdueAgingPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
