using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Loans;
using Finance.Domain.Categories;
using Finance.Domain.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Loans;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Loans;

/// <summary>
/// Finance.Loans.View. SR-5.13 «لوحة القروض»: every block follows the center and village filters. A fixed number of
/// commands whatever the row count - the read model's three, plus one for the reviews and one for the last 12 months.
/// <para>D-31: the overall KPIs count the loans whose payout was approved (Active, Paid, WrittenOff) - money that actually
/// went out; a loan not paid out yet is in the status counts only.</para>
/// </summary>
internal sealed class GetLoanDashboardHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<GetLoanDashboardQuery, LoanDashboard>
{
    public async Task<Result<LoanDashboard>> HandleAsync(GetLoanDashboardQuery query, CancellationToken ct = default)
    {
        IQueryable<Loan> loans = db.Loans.ApplyFundScope(fundContext).Where(l => l.Status != LoanStatus.Cancelled)
            .Where(l => db.Borrowers.Any(b => b.Id == l.BorrowerId
                && (query.CenterId == null || b.CenterId == query.CenterId)
                && (query.VillageId == null || b.VillageId == query.VillageId)));
        (DateOnly today, int grace) = await LoanReadModel.ClockAsync(db, timeProvider, ct);
        IReadOnlyList<LoanRead> all = await LoanReadModel.LoadAsync(db, fundContext, loans, today, grace, ct);
        List<LoanRead> out_ = [.. all.Where(r => r.Loan.Status is LoanStatus.Active or LoanStatus.Paid or LoanStatus.WrittenOff)];

        decimal netDue = out_.Sum(r => r.Loan.NetDue);
        decimal collected = out_.Sum(r => r.Loan.CollectedAmount);
        var overall = new LoanOverallKpis(
            out_.Select(r => r.Loan.BorrowerId).Distinct().Count(), out_.Sum(r => r.Loan.Amount), netDue, collected,
            out_.Sum(r => r.Figures.Remaining), Rate(collected, netDue));

        decimal required = all.Sum(r => r.Figures.AmountThisMonth);
        decimal paidThisMonth = all.Sum(r => r.Figures.PaidThisMonth);
        Guid[] ids = [.. all.Select(r => r.Loan.Id)];
        int reviews = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .CountAsync(t => t.LoanId != null && ids.Contains(t.LoanId.Value) && t.NeedsReview
                && t.Status != TransactionStatus.Rejected && t.Status != TransactionStatus.Cancelled, ct);
        var month = new LoanMonthKpis(
            all.Where(r => r.Figures.AmountThisMonth > 0).Select(r => r.Loan.BorrowerId).Distinct().Count(), required, paidThisMonth,
            Rate(paidThisMonth, paidThisMonth + required), all.Where(IsLate).Select(r => r.Loan.BorrowerId).Distinct().Count(), reviews);

        List<LoanRequiredRow> requiredRows = [.. all.Where(r => r.Figures.RequiredThisMonth > 0 && r.Figures.AmountThisMonth > 0)
            .OrderByDescending(r => r.Figures.AmountThisMonth).ThenBy(r => r.Item.Number)
            .Select(r => new LoanRequiredRow(r.Loan.Id, r.Item.Number, r.Item.BorrowerName, r.Item.NationalId, r.Item.Phone, r.Item.CenterNameAr,
                r.Item.VillageNameAr, r.Item.ProductNameAr, r.Figures.RequiredThisMonth, r.Figures.Late, r.Figures.AmountThisMonth,
                r.Figures.PaidThisMonth, r.Figures.FirstUnpaid))];

        DateOnly from = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
        var collections = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId != null && ids.Contains(t.LoanId.Value) && t.Type == TransactionType.Income
                && t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null && t.Date >= from && t.Date <= today)
            .GroupBy(t => new { t.Date.Year, t.Date.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Amount = g.Sum(t => t.Amount), Count = g.Count() })
            .ToListAsync(ct);
        List<LoanMonthRow> last12 = [.. Enumerable.Range(0, 12).Select(i => from.AddMonths(i)).Select(m =>
        {
            var hit = collections.FirstOrDefault(c => c.Year == m.Year && c.Month == m.Month);
            return new LoanMonthRow(m.Year, m.Month, hit?.Amount ?? 0, hit?.Count ?? 0);
        })];

        return Result.Success(new LoanDashboard(
            today, overall, month, requiredRows,
            Group(out_, all, r => (r.Item.CenterId, r.Item.CenterNameAr)),
            Group(out_, all, r => (r.Item.VillageId, r.Item.VillageNameAr)),
            Group(out_, all, r => (r.Item.ProjectId, r.Item.ProjectNameAr)),
            all.GroupBy(r => r.Figures.DisplayStatus.ToString()).ToDictionary(g => g.Key, g => g.Count()),
            last12,
            [.. all.Where(IsLate).OrderByDescending(r => r.Figures.Late).ThenByDescending(r => r.Figures.Remaining).ThenBy(r => r.Item.Number)
                .Take(10).Select(r => new LoanLateRow(r.Loan.Id, r.Item.Number, r.Item.BorrowerName, r.Item.Phone, r.Figures.Late, r.Figures.Remaining, r.Figures.FirstUnpaid,
                    r.Item.CenterNameAr, r.Item.VillageNameAr))]));
    }

    /// <summary>Late is an active loan's only, as in the loans list: nothing can be collected on an opening loan not yet activated
    /// or on a written-off one, although their schedules hold unpaid installments.</summary>
    private static bool IsLate(LoanRead r) => r.Loan.Status == LoanStatus.Active && r.Figures.Late > 0;

    private static decimal Rate(decimal part, decimal whole) => whole == 0 ? 0 : Math.Round(part / whole, 4, MidpointRounding.AwayFromZero);

    /// <summary>A block "by center / village / project": count, funding, due, collected, remaining and rate over the paid-out
    /// loans; required this month and late over every loan in the group.</summary>
    private static List<LoanGroupRow> Group(List<LoanRead> paidOut, IReadOnlyList<LoanRead> all, Func<LoanRead, (Guid Id, string Name)> key) => [.. all.GroupBy(key).Select(g =>
        {
            List<LoanRead> outs = [.. paidOut.Where(r => key(r) == g.Key)];
            decimal netDue = outs.Sum(r => r.Loan.NetDue);
            decimal collected = outs.Sum(r => r.Loan.CollectedAmount);
            return new LoanGroupRow(g.Key.Id, g.Key.Name, outs.Count, outs.Sum(r => r.Loan.Amount), netDue, collected, outs.Sum(r => r.Figures.Remaining),
                Rate(collected, netDue), g.Sum(r => r.Figures.AmountThisMonth), g.Count(IsLate));
        }).OrderBy(r => r.NameAr).ThenBy(r => r.Id)];
}

/// <summary>
/// Rev. 2: what the borrowers owe as of a date (D-15) - the position report and the fund summary use this one rule:
/// Σ NetDue of the loans whose payout is approved with a date ≤ <c>asOf</c> (and not reversed by then), less the approved
/// collections dated ≤ <c>asOf</c> (not reversed by then), less the approved write-offs (E5 on a loan) dated ≤ <c>asOf</c>
/// (not reversed by then). A reversal counts from its own date.
/// <para>R2-FIX-1 (I-1, B3): plus the opening loans - no payout document, so they enter at their
/// <c>OpeningAsOfDate</c> ≤ <c>asOf</c> with NetDue less their collected-so-far (Σ live opening allocations); their later
/// document collections and write-offs are subtracted like any loan's.</para>
/// </summary>
internal static class LoanBalances
{
    /// <summary>R2-FIX-1 (B2/B3) «قروض قائمة عند البدء»: what the opening loans (Active, Paid or WrittenOff - not one still
    /// AwaitingApproval, not a cancelled one) owed at go-live, counted from their as-of date.</summary>
    public static async Task<decimal> OpeningAsync(FinanceDbContext db, IFundContext fundContext, DateOnly asOf, Guid? fundId, CancellationToken ct) =>
        await db.Loans.AsNoTracking().ApplyFundScope(fundContext)
            .Where(l => l.IsOpeningBalance && (l.Status == LoanStatus.Active || l.Status == LoanStatus.Paid || l.Status == LoanStatus.WrittenOff)
                && l.OpeningAsOfDate <= asOf && (fundId == null || l.FundId == fundId))
            .Select(l => (decimal?)(l.NetDue
                - (db.LoanAllocations.Where(a => a.LoanId == l.Id && a.IsOpening && !a.IsReversed).Sum(a => (decimal?)a.Amount) ?? 0m)))
            .SumAsync(ct) ?? 0m;

    public static async Task<decimal> OutstandingAsync(FinanceDbContext db, IFundContext fundContext, DateOnly asOf, Guid? fundId, CancellationToken ct)
    {
        IQueryable<Finance.Domain.Transactions.FinancialTransaction> docs = db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId != null && (fundId == null || t.FundId == fundId) && t.Status == TransactionStatus.Approved && t.Date <= asOf
                && (t.ReversedByTransactionId == null
                    || !db.FinancialTransactions.Any(r => r.Id == t.ReversedByTransactionId && r.Status == TransactionStatus.Approved && r.Date <= asOf)));

        decimal paidOut = await docs.Where(t => t.Type == TransactionType.Expense)
            .Join(db.Loans.ApplyFundScope(fundContext), t => t.LoanId, l => l.Id, (t, l) => l.NetDue)
            .SumAsync(x => (decimal?)x, ct) ?? 0m;
        decimal collected = await docs.Where(t => t.Type == TransactionType.Income).SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
        decimal writtenOff = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.LoanId != null && e.Template == EntryTemplate.Forgive && e.ReversalOfId == null && e.Date <= asOf
                && (fundId == null || e.FundId == fundId)
                && (e.Status == EntryStatus.Approved
                    || e.Status == EntryStatus.Reversed && !db.SimpleEntries.Any(m => m.Id == e.ReversedByEntryId && m.Date <= asOf)))
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        decimal opening = await OpeningAsync(db, fundContext, asOf, fundId, ct);
        return paidOut + opening - collected - writtenOff;
    }
}

/// <summary>
/// Finance.Loans.View. The loan fund over a range (ledger-based, ties to the fund's cash): opening + donations + collections
/// + other income − payouts − other expenses + transfers/adjustments + reversals = closing. R10: AnyFund expenses paid from
/// the loan fund appear on their own line, «مصروفات أخرى من صندوق القرض». <c>AccountId</c> narrows the cash lines to one
/// loan-fund account. Grants = Σ discount of the loans whose payout was approved in the range (D-R2-1).
/// </summary>
internal sealed class GetLoanFundSummaryValidator : FluentValidation.AbstractValidator<GetLoanFundSummaryQuery>
{
    public GetLoanFundSummaryValidator() =>
        RuleFor(q => q).Must(q => q.From is null || q.To is null || q.From <= q.To).OverridePropertyName("From")
            .WithMessage("تاريخ البداية يجب ألا يكون بعد تاريخ النهاية.");
}

internal sealed class GetLoanFundSummaryHandler(FinanceDbContext db, IFundContext fundContext, TimeProvider timeProvider)
    : IQueryHandler<GetLoanFundSummaryQuery, LoanFundSummary>
{
    public async Task<Result<LoanFundSummary>> HandleAsync(GetLoanFundSummaryQuery query, CancellationToken ct = default)
    {
        Result<Guid> fund = await LoanRules.LoanFundAsync(db, ct);
        if (fund.IsFailure)
        {
            return Result.Failure<LoanFundSummary>(fund.Error);
        }

        Guid fundId = fund.Value;
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, fundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<LoanFundSummary>(scope.Error);
        }

        DateOnly to = query.To ?? OrganizationCalendar.Today(timeProvider);
        DateOnly from = query.From ?? new DateOnly(to.Year, 1, 1);

        IQueryable<Finance.Domain.Transactions.MoneyLedgerEntry> ledger = db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.FundId == fundId && (query.AccountId == null || e.AccountId == query.AccountId));
        decimal opening = await ledger.Where(e => e.Date < from).SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        var lines = await ledger.Where(e => e.Date >= from && e.Date <= to)
            .GroupJoin(db.TransactionCategories, e => e.CategoryId, c => c.Id, (e, cs) => new { e, cs })
            .SelectMany(x => x.cs.DefaultIfEmpty(), (x, c) => new { x.e.EntryType, Code = c == null ? null : c.Code, x.e.Amount })
            .GroupBy(x => new { x.EntryType, x.Code })
            .Select(g => new { g.Key.EntryType, g.Key.Code, Sum = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        decimal Sum(Func<LedgerEntryType, string?, bool> pick) => lines.Where(l => pick(l.EntryType, l.Code)).Sum(l => l.Sum);
        decimal donations = Sum((t, c) => t == LedgerEntryType.Income && c == TransactionCategory.SystemCodes.LoanDonations);
        decimal collections = Sum((t, c) => t == LedgerEntryType.Income && c == TransactionCategory.SystemCodes.LoanRepayment);
        decimal otherIncome = Sum((t, c) => t == LedgerEntryType.Opening
            || t == LedgerEntryType.Income && c != TransactionCategory.SystemCodes.LoanDonations && c != TransactionCategory.SystemCodes.LoanRepayment);
        decimal payouts = -Sum((t, c) => t == LedgerEntryType.Expense && c == TransactionCategory.SystemCodes.LoanPayout);
        decimal otherExpenses = -Sum((t, c) => t == LedgerEntryType.Expense && c != TransactionCategory.SystemCodes.LoanPayout);
        decimal movements = Sum((t, _) => t is LedgerEntryType.TransferIn or LedgerEntryType.TransferOut or LedgerEntryType.AdjustmentIn or LedgerEntryType.AdjustmentOut);
        decimal reversals = Sum((t, _) => t is LedgerEntryType.ReversalIn or LedgerEntryType.ReversalOut);
        decimal closing = opening + lines.Sum(l => l.Sum);

        decimal grants = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.FundId == fundId && t.LoanId != null && t.Type == TransactionType.Expense && t.Status == TransactionStatus.Approved
                && t.ReversedByTransactionId == null && t.Date >= from && t.Date <= to)
            .Join(db.Loans.ApplyFundScope(fundContext), t => t.LoanId, l => l.Id, (t, l) => l.DiscountAmount)
            .SumAsync(x => (decimal?)x, ct) ?? 0m;
        decimal writeOffs = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => e.FundId == fundId && e.LoanId != null && e.Template == EntryTemplate.Forgive && e.ReversalOfId == null
                && e.Status == EntryStatus.Approved && e.Date >= from && e.Date <= to)
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        decimal outstanding = await LoanBalances.OutstandingAsync(db, fundContext, to, fundId, ct);
        decimal openingLoans = await LoanBalances.OpeningAsync(db, fundContext, to, fundId, ct);

        List<LoanDonorRow> donors = [.. (await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
                .Where(t => t.FundId == fundId && t.Type == TransactionType.Income && t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null
                    && t.Date >= from && t.Date <= to && (query.AccountId == null || t.AccountId == query.AccountId)
                    && db.TransactionCategories.Any(c => c.Id == t.CategoryId && c.Code == TransactionCategory.SystemCodes.LoanDonations))
                .GroupBy(t => new { t.SourceSupplierId, t.SourceText })
                .Select(g => new { g.Key.SourceSupplierId, g.Key.SourceText, Amount = g.Sum(t => t.Amount), Count = g.Count() })
                .ToListAsync(ct))
            .OrderByDescending(d => d.Amount).ThenBy(d => d.SourceText).Take(10)
            .Select(d => new LoanDonorRow(d.SourceSupplierId, d.SourceText ?? "", d.Amount, d.Count))];

        return Result.Success(new LoanFundSummary(
            from, to, query.AccountId, opening, donations, collections, payouts, otherIncome, otherExpenses, movements, reversals, closing,
            outstanding, grants, writeOffs, donors, openingLoans));
    }
}
