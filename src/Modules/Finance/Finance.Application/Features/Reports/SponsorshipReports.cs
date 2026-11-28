using System.Globalization;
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
using Finance.Domain.Sponsorships;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Reports;

internal sealed class GetMonthlySponsorshipReportValidator : AbstractValidator<GetMonthlySponsorshipReportQuery>
{
    public GetMonthlySponsorshipReportValidator() => this.ApplyDateRangeRules(q => q.From, q => q.To);
}

/// <summary>
/// Finance.Reports.View - BS-A9 R-S1 «ملخص الكفالات الشهري». One row per calendar month the range touches, plus a totals row.
/// The installment figures are each month's whole due installments over the owed set (<see cref="SponsorshipOwed"/>, P3) -
/// so the current month's row equals the dashboard's <c>currentMonth</c>; <c>unpaidNow</c> is that month's late installments
/// (THE late rule, <see cref="OverdueInstallments"/>) still unpaid today. The money figures are by document date inside the
/// range (<see cref="SponsorshipMoney"/>) - so the totals equal the dashboard's range totals. Everything is as of today, not a
/// historical snapshot (the <c>note</c>, P5). Set-based: one grouped installment query, the late rule's three, the money's
/// four.
/// </summary>
internal sealed class GetMonthlySponsorshipReportHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<GetMonthlySponsorshipReportQuery, MonthlySponsorshipReport>
{
    public const string NoteAr = "الأرقام كما هي اليوم، وليست لقطة تاريخية: «المحصّل عن الشهر» و«غير المسدد حتى اليوم» تتغيّر بالدفعات اللاحقة.";

    public async Task<Result<MonthlySponsorshipReport>> HandleAsync(GetMonthlySponsorshipReportQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<DateRange> resolved = SponsorshipRanges.Resolve(query.From, query.To, today);
        if (resolved.IsFailure)
        {
            return Result.Failure<MonthlySponsorshipReport>(resolved.Error);
        }

        if (query.FundId is Guid fundId)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<MonthlySponsorshipReport>(scope.Error);
            }
        }

        DateRange range = resolved.Value!;
        DateOnly first = SponsorshipRanges.MonthStart(range.From);
        DateOnly last = SponsorshipRanges.MonthEnd(range.To);
        var due = await (
                from i in db.SponsorshipInstallments.AsNoTracking()
                join s in SponsorshipOwed.Query(db, fundContext, query.FundId) on i.SponsorshipId equals s.Id
                where i.State == InstallmentState.Open && i.DueDate >= first && i.DueDate <= last
                group i by new { i.DueDate.Year, i.DueDate.Month } into g
                select new { g.Key.Year, g.Key.Month, Required = g.Sum(x => x.ExpectedAmount), Paid = g.Sum(x => x.PaidAmount) })
            .ToListAsync(ct);
        List<(Sponsorship Sponsorship, SponsorshipInstallment Installment, int Grace, int Days)> late =
            await OverdueInstallments.LoadAsync(db, fundContext, today, null, query.FundId, ct);
        SponsorshipMoney money = await SponsorshipMoney.LoadAsync(db, fundContext, query.FundId, range.From, range.To, ct);
        // FIX-S1: the Monthly sponsor-months from the one loader and the one rule set (SponsorMonthRules), in memory.
        SponsorMonthData monthly = await SponsorMonthData.LoadAsync(db, fundContext, query.FundId, null, ct);
        Guid[] sponsors = [.. monthly.BySponsor.Select(g => g.Key)];
        IReadOnlyList<LateMonth> lateMonths = monthly.AllLateMonths(today);

        List<MonthlySponsorshipRow> rows = [];
        for (DateOnly m = first; m <= last; m = m.AddMonths(1))
        {
            DateOnly end = SponsorshipRanges.MonthEnd(m);
            var d = due.FirstOrDefault(x => x.Year == m.Year && x.Month == m.Month);
            decimal required = d?.Required ?? 0m;
            decimal paid = d?.Paid ?? 0m;
            decimal unpaid = late.Where(x => x.Installment.DueDate >= m && x.Installment.DueDate <= end)
                .Sum(x => x.Installment.ExpectedAmount - x.Installment.PaidAmount);
            DateOnly moneyFrom = m < range.From ? range.From : m;
            DateOnly moneyTo = end > range.To ? range.To : end;
            decimal mRequired = sponsors.Sum(s => monthly.Required(s, m));
            decimal mPaid = sponsors.Sum(s => SponsorMonthRules.PaidCapped(monthly.Required(s, m), monthly.Paid(s, m)));
            decimal mUnpaid = lateMonths.Where(x => x.Month == m).Sum(x => x.Remaining);
            rows.Add(new MonthlySponsorshipRow(
                m, end, required + mRequired, paid + mPaid, required - paid + mRequired - mPaid, unpaid + mUnpaid, money.PaidOut(moneyFrom, moneyTo),
                money.Collected(moneyFrom, moneyTo), mRequired, mPaid, mRequired - mPaid, mUnpaid));
        }

        var total = new MonthlySponsorshipRow(
            null, null, rows.Sum(x => x.Required), rows.Sum(x => x.CollectedForMonth), rows.Sum(x => x.Remaining), rows.Sum(x => x.UnpaidNow),
            rows.Sum(x => x.PaidOut), rows.Sum(x => x.CashReceived), rows.Sum(x => x.MonthlyRequired), rows.Sum(x => x.MonthlyCollected),
            rows.Sum(x => x.MonthlyRemaining), rows.Sum(x => x.MonthlyUnpaidNow));
        return Result.Success(new MonthlySponsorshipReport(range, rows, total, NoteAr));
    }
}

internal sealed class GetSponsorsDueReportValidator : AbstractValidator<GetSponsorsDueReportQuery>
{
    public GetSponsorsDueReportValidator()
    {
        RuleFor(q => q.Month).Must(m => m is null || SponsorsDueMonth.TryParse(m, out _)).WithMessage("الشهر يُكتب بالصيغة yyyy-MM.");
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

internal static class SponsorsDueMonth
{
    public static bool TryParse(string value, out DateOnly monthStart) =>
        DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out monthStart);
}

/// <summary>
/// Finance.Reports.View - BS-A9 R-S2 «المطلوب من الكفلاء». The dashboard's sponsor rows for one month, uncapped and paged, plus
/// email - the same <see cref="SponsorDueBuilder"/>, so the dashboard's 20 are this report's first 20 (same month, default
/// <c>onlyWithDue</c>). N3: <c>month</c> is <c>yyyy-MM</c>, between the earliest sponsorship start in scope and the current
/// month + 12; a future month shows what will be required and the advance already paid. "Late earlier" is what is late today
/// on installments due before that month.
/// </summary>
internal sealed class GetSponsorsDueReportHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, ISupplierDirectory suppliers)
    : IQueryHandler<GetSponsorsDueReportQuery, SponsorsDueReport>
{
    public async Task<Result<SponsorsDueReport>> HandleAsync(GetSponsorsDueReportQuery query, CancellationToken ct = default)
    {
        if (query.FundId is Guid fundId)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<SponsorsDueReport>(scope.Error);
            }
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly current = SponsorshipRanges.MonthStart(today);
        DateOnly month = query.Month is string m && SponsorsDueMonth.TryParse(m, out DateOnly parsed) ? parsed : current;
        DateOnly? earliest = await SponsorshipOwed.Query(db, fundContext, query.FundId).MinAsync(s => (DateOnly?)s.StartDate, ct);
        // FIX-S1: the Monthly sponsor-months (one loader, SponsorMonthRules) - their earliest start month widens the range too.
        SponsorMonthData monthly = await SponsorMonthData.LoadAsync(db, fundContext, query.FundId, null, ct);
        DateOnly? earliestMonthly = monthly.Sponsorships.Count == 0 ? null : monthly.Sponsorships.Min(s => s.Terms.StartMonth);
        if (earliestMonthly is DateOnly em && (earliest is null || em < earliest))
        {
            earliest = em;
        }

        DateOnly lowest = earliest is DateOnly e ? SponsorshipRanges.MonthStart(e) : current;
        if (month < (lowest < current ? lowest : current) || month > current.AddMonths(12))
        {
            return Result.Failure<SponsorsDueReport>(FinanceReportErrors.MonthOutOfRange);
        }

        SponsorDueResult result = await SponsorDueBuilder.BuildAsync(db, fundContext, suppliers, query.FundId, month, today, ct);
        IReadOnlyList<SponsorDueRow> monthlyRows = await MonthlySponsorDue.BuildAsync(monthly, suppliers, month, today, ct);
        List<SponsorDueRow> rows = [.. result.Rows.Concat(monthlyRows)
            .Where(x => !query.OnlyWithDue || x.TotalDue > 0)
            .OrderByDescending(r => r.TotalDue).ThenBy(r => r.SponsorNameAr).ThenBy(r => r.SponsorSupplierId).ThenBy(r => r.Model)];
        var total = new SponsorDueRow(
            Guid.Empty, "الإجمالي", null, rows.Sum(x => x.Sponsorships), rows.Sum(x => x.RequiredThisMonth), rows.Sum(x => x.PaidThisMonth),
            rows.Sum(x => x.RemainingThisMonth), rows.Sum(x => x.LateEarlierMonths), rows.Sum(x => x.TotalDue), rows.Sum(x => x.Advance), null);
        return Result.Success(new SponsorsDueReport(month, SponsorshipRanges.MonthEnd(month), rows.ToPagedList(query.Page, query.PageSize), total));
    }
}

/// <summary>
/// FIX-S1: R-S2's Monthly rows - one per sponsor with Monthly sponsorships (<see cref="SponsorDueRow.Model"/> 2), beside his
/// legacy row from <see cref="SponsorDueBuilder"/> (Model 1, its own reader). The figures are the sponsor's month screen's:
/// required, paid (capped, M5) and remaining of <c>month</c>; «متأخر من أشهر سابقة» = the late months before it as of today
/// (<see cref="SponsorMonthData.LateMonths"/> - for the current month that is the screen's arrears); the advance is what is
/// counted for months after the current one. In memory from the loader, one supplier-directory call.
/// </summary>
internal static class MonthlySponsorDue
{
    public static async Task<IReadOnlyList<SponsorDueRow>> BuildAsync(
        SponsorMonthData monthly, ISupplierDirectory suppliers, DateOnly month, DateOnly today, CancellationToken ct)
    {
        DateOnly current = SponsorMonthRules.MonthOf(today);
        Guid[] sponsorIds = [.. monthly.BySponsor.Select(g => g.Key)];
        if (sponsorIds.Length == 0)
        {
            return [];
        }

        var contacts = (await suppliers.GetContactsAsync(sponsorIds, ct)).ToDictionary(x => x.Id);
        List<SponsorDueRow> rows = [];
        foreach (Guid id in sponsorIds)
        {
            decimal required = monthly.Required(id, month);
            decimal paid = SponsorMonthRules.PaidCapped(required, monthly.Paid(id, month));
            List<LateMonth> lateEarlier = [.. monthly.LateMonths(id, today).Where(x => x.Month < month)];
            decimal advance = monthly.CreditsBySponsor[id].Where(c => c.Month > current && c.State == CreditState.Counted).Sum(c => c.Amount);
            decimal late = lateEarlier.Sum(x => x.Remaining);
            if (required <= 0 && late <= 0 && advance <= 0)
            {
                continue;
            }

            int sponsorships = monthly.Covering(id, month).Select(s => s.Id)
                .Union(lateEarlier.SelectMany(x => monthly.Covering(id, x.Month)).Select(s => s.Id)).Count();
            SupplierContactRef? contact = contacts.GetValueOrDefault(id);
            rows.Add(new SponsorDueRow(
                id, contact?.NameAr ?? string.Empty, contact?.Phone, sponsorships, required, paid, required - paid, late,
                required - paid + late, advance, monthly.LastPayment(id), contact?.Email, (int)SponsorshipModel.Monthly));
        }

        return rows;
    }
}

internal sealed class GetSponsorshipPaidOutReportValidator : AbstractValidator<GetSponsorshipPaidOutReportQuery>
{
    public GetSponsorshipPaidOutReportValidator()
    {
        this.ApplyDateRangeRules(q => q.From, q => q.To);
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
    }
}

/// <summary>
/// Finance.Reports.View - BS-A9 R-S3 «مصروفات الكفالات». Every approved expense whose payee is a sponsored beneficiary (a
/// beneficiary with at least one non-Draft sponsorship, any fund) by document date in the range, and every approved reversal
/// of one as a negative row on the reversal's own date - so <c>total</c> is the dashboard's <c>paidOutInRange</c> for the same
/// filter. Subtotals per month and per beneficiary cover every row; only the rows are paged. Set-based: two queries for the
/// rows (expenses, reversals), one each for category and account names, one beneficiary directory call.
/// </summary>
internal sealed class GetSponsorshipPaidOutReportHandler(
    FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider, IFamilyDirectory beneficiaries)
    : IQueryHandler<GetSponsorshipPaidOutReportQuery, SponsorshipPaidOutReport>
{
    public async Task<Result<SponsorshipPaidOutReport>> HandleAsync(GetSponsorshipPaidOutReportQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<DateRange> resolved = SponsorshipRanges.Resolve(query.From, query.To, today);
        if (resolved.IsFailure)
        {
            return Result.Failure<SponsorshipPaidOutReport>(resolved.Error);
        }

        if (query.FundId is Guid fundId)
        {
            Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
            if (scope.IsFailure)
            {
                return Result.Failure<SponsorshipPaidOutReport>(scope.Error);
            }
        }

        DateRange range = resolved.Value!;
        IQueryable<FinancialTransaction> all = db.FinancialTransactions.AsNoTracking();
        IQueryable<Guid> sponsored = db.Sponsorships.AsNoTracking().Where(s => s.Status != SponsorshipStatus.Draft).Select(s => s.FamilyId);
        IQueryable<FinancialTransaction> approved = all.ApplyFundScope(fundContext)
            .Where(t => t.Status == TransactionStatus.Approved && t.Date >= range.From && t.Date <= range.To)
            .Where(t => query.FundId == null || t.FundId == query.FundId);
        var expenses = await approved
            .Where(t => t.Type == TransactionType.Expense && t.PayeeFamilyId != null && sponsored.Contains(t.PayeeFamilyId.Value)
                && (query.FamilyId == null || t.PayeeFamilyId == query.FamilyId))
            .Select(t => new { t.Id, t.Date, t.Number, IsReversal = false, FamilyId = t.PayeeFamilyId!.Value, t.Amount, t.CategoryId, t.AccountId })
            .ToListAsync(ct);
        var reversals = await (
                from t in approved
                where t.Type == TransactionType.Reversal
                join o in all on t.ReversesTransactionId equals o.Id
                where o.Type == TransactionType.Expense && o.PayeeFamilyId != null && sponsored.Contains(o.PayeeFamilyId.Value)
                    && (query.FamilyId == null || o.PayeeFamilyId == query.FamilyId)
                select new { t.Id, t.Date, t.Number, IsReversal = true, FamilyId = o.PayeeFamilyId!.Value, t.Amount, o.CategoryId, o.AccountId })
            .ToListAsync(ct);
        var docs = expenses.Concat(reversals).ToList();

        Guid[] categoryIds = [.. docs.Where(x => x.CategoryId != null).Select(x => x.CategoryId!.Value).Distinct()];
        Guid[] accountIds = [.. docs.Where(x => x.AccountId != null).Select(x => x.AccountId!.Value).Distinct()];
        Guid[] beneficiaryIds = [.. docs.Select(x => x.FamilyId).Distinct()];
        Dictionary<Guid, string> categories = categoryIds.Length == 0 ? [] : await db.TransactionCategories.AsNoTracking()
            .Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
        Dictionary<Guid, string> accounts = accountIds.Length == 0 ? [] : await db.FinancialAccounts.AsNoTracking().ApplyFundScope(fundContext)
            .Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.NameAr, ct);
        Dictionary<Guid, string> names = beneficiaryIds.Length == 0 ? [] : (await beneficiaries.GetAsync(beneficiaryIds, ct)).ToDictionary(b => b.Id, b => b.FullNameAr);
        // FIX-S1: which payee families a Monthly sponsorship covers (one query) - the row's appended Model.
        HashSet<Guid> monthlyFamilies = beneficiaryIds.Length == 0 ? [] : [.. await db.Sponsorships.AsNoTracking()
            .Where(s => s.Model == SponsorshipModel.Monthly && s.Status != SponsorshipStatus.Draft && beneficiaryIds.Contains(s.FamilyId))
            .Select(s => s.FamilyId).Distinct().ToListAsync(ct)];

        List<SponsorshipPaidOutRow> rows = [.. docs
            .Select(x => new SponsorshipPaidOutRow(
                x.Id, x.Date, x.Number, x.IsReversal, x.FamilyId, names.GetValueOrDefault(x.FamilyId, string.Empty),
                x.IsReversal ? -x.Amount : x.Amount,
                x.CategoryId is Guid c ? categories.GetValueOrDefault(c) : null, x.AccountId is Guid a ? accounts.GetValueOrDefault(a) : null,
                monthlyFamilies.Contains(x.FamilyId) ? (int)SponsorshipModel.Monthly : (int)SponsorshipModel.Legacy))
            .OrderBy(r => r.Date).ThenBy(r => r.Number).ThenBy(r => r.TransactionId)];
        List<PaidOutMonthTotal> byMonth = [.. rows.GroupBy(r => SponsorshipRanges.MonthStart(r.Date)).OrderBy(g => g.Key)
            .Select(g => new PaidOutMonthTotal(g.Key, g.Sum(r => r.Amount)))];
        List<PaidOutBeneficiaryTotal> byBeneficiary = [.. rows.GroupBy(r => (r.FamilyId, r.FamilyNameAr))
            .Select(g => new PaidOutBeneficiaryTotal(g.Key.FamilyId, g.Key.FamilyNameAr, g.Sum(r => r.Amount)))
            .OrderByDescending(x => x.Amount).ThenBy(x => x.FamilyNameAr).ThenBy(x => x.FamilyId)];
        return Result.Success(new SponsorshipPaidOutReport(range, rows.Sum(r => r.Amount), byMonth, byBeneficiary, rows.ToPagedList(query.Page, query.PageSize)));
    }
}
