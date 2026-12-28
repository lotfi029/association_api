using BuildingBlocks;
using BuildingBlocks.Messaging;
using Finance.Contracts;
using Finance.Contracts.Reports;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Transactions;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Ledger;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Reports;

internal sealed class GetSummaryReportValidator : AbstractValidator<GetSummaryReportQuery>
{
    public GetSummaryReportValidator()
    {
        RuleFor(q => q).Must(q => q.From <= q.To).WithName("To").WithMessage("تاريخ النهاية يجب ألا يسبق تاريخ البداية.");
        RuleFor(q => q.To).Must(d => d.Year <= 2100).WithMessage("تاريخ النهاية خارج النطاق.");
    }
}

/// <summary>
/// Finance.Reports.View - «ملخص الحسابات»: income, expense and net per fund, the balances at both ends of the period, and the
/// loans collected against what was required. The same number of commands whatever the number of funds and accounts.
/// <para>
/// Income and expense are the posted documents dated in the period, without loan payouts and collections, and without a document
/// that was reversed - whenever that was. So a past month changes when one of its documents is reversed later (the owner's
/// choice), and the figures can differ from two reports that stay gross: the income and expense report shows a reversed document
/// in its own month and what was taken back apart, in the month of the reversal; the fund statement has the reversals on their
/// own lines. Both also count a loan's payout and collections as expense and income.
/// </para>
/// </summary>
internal sealed class GetSummaryReportHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser user)
    : IQueryHandler<GetSummaryReportQuery, SummaryReport>
{
    public async Task<Result<SummaryReport>> HandleAsync(GetSummaryReportQuery query, CancellationToken ct = default)
    {
        if (query.FundId is Guid asked && (await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, asked, ct)).IsFailure)
        {
            return Result.Failure<SummaryReport>(FinanceErrors.FundNotFound);
        }

        Guid[]? own = await FundPockets.WithAsync(db, query.FundId, ct);
        IQueryable<MoneyLedgerEntry> ledger = db.MoneyLedger.AsNoTracking().ApplyFundScope(fundContext)
            .Where(e => own == null || own.Contains(e.FundId));
        List<FundAccountSum> opening = await FundBalances.SumsAsync(ledger.Where(e => e.Date < query.From), ct);
        List<FundAccountPart> closing = await FundBalances.PartsAsync(db, ledger.Where(e => e.Date <= query.To), ct);

        // The active funds, and a stopped one that had a movement by the end of the period.
        Guid[] moved = [.. closing.Select(p => p.FundId).Distinct()];
        List<FundLine> funds = await FundTree.ListAsync(
            db.Funds.AsNoTracking().ApplyFundScope(fundContext)
                .Where(f => f.Id == query.FundId
                    || (own == null || own.Contains(f.Id)) && (f.IsActive || moved.Contains(f.Id) || db.Funds.Any(p => p.ParentFundId == f.Id && moved.Contains(p.Id))))
                .OrderBy(f => f.Kind).ThenBy(f => f.Code), ct);

        var flows = await (
                from e in ledger
                where e.Date >= query.From && e.Date <= query.To
                    && (e.EntryType == LedgerEntryType.Income || e.EntryType == LedgerEntryType.Expense)
                join t in db.FinancialTransactions on e.TransactionId equals t.Id
                where t.LoanId == null && t.ReversedByTransactionId == null
                group e by new { e.FundId, e.EntryType } into g
                select new { g.Key.FundId, g.Key.EntryType, Sum = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        List<SummaryFund> rows = [.. funds.Select(f =>
        {
            decimal before = opening.Where(s => f.With.Contains(s.FundId)).Sum(s => s.Amount);
            decimal after = closing.Where(p => f.With.Contains(p.FundId)).Sum(p => p.Amount);
            decimal income = flows.Where(x => f.With.Contains(x.FundId) && x.EntryType == LedgerEntryType.Income).Sum(x => x.Sum);
            decimal expense = -flows.Where(x => f.With.Contains(x.FundId) && x.EntryType == LedgerEntryType.Expense).Sum(x => x.Sum);
            decimal net = income - expense;
            return new SummaryFund(f.Id, f.NameAr, before, income, expense, net, after - before - net, after, f.ParentId);
        })];
        List<SummaryFund> whole = [.. rows.Where(r => r.ParentFundId is null)];
        var total = new SummaryTotal(
            whole.Sum(r => r.Opening), whole.Sum(r => r.Income), whole.Sum(r => r.Expense), whole.Sum(r => r.Net), whole.Sum(r => r.Other),
            whole.Sum(r => r.Closing));

        // An account two of the funds use is one line: their parts together. GroupBy keeps the order (type, then number).
        var openingByAccount = opening.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));
        List<SummaryAccount> accounts = [.. closing.GroupBy(p => p.Account.Id).Select(g =>
        {
            FinancialAccount a = g.First().Account;
            return new SummaryAccount(a.Id, a.Number, a.NameAr, a.Type.ToString(), openingByAccount.GetValueOrDefault(a.Id), g.Sum(p => p.Amount));
        })];
        List<SummaryAccount> cash = [.. accounts.Where(a => a.Type == nameof(AccountType.Cash))];
        List<SummaryAccount> bank = [.. accounts.Where(a => a.Type == nameof(AccountType.Bank))];

        Guid[] loanFunds = [.. funds.Where(f => f.Kind == FundKind.Loan).Select(f => f.Id)];
        SummaryLoans? loans = loanFunds.Length > 0 && user.HasPermission(FinancePermissions.Loans.View)
            ? await LoansAsync(loanFunds, query.From, query.To, ct)
            : null;

        return Result.Success(new SummaryReport(
            query.From, query.To, rows, total, accounts,
            cash.Sum(a => a.Opening), cash.Sum(a => a.Closing), bank.Sum(a => a.Opening), bank.Sum(a => a.Closing), loans));
    }

    /// <summary>
    /// Required: the installments due in the period of the loans that were paid out. As on the loan dashboard, a cancelled loan asks
    /// nothing, a written-off one nothing beyond what was paid of it, and what was collected of an opening loan before the system
    /// is not asked again (it has no document, so it is not in Collected either).
    /// <para>It is not the dashboard's «المطلوب هذا الشهر»: that one is what is still UNPAID of everything due up to the end of this
    /// month, late months included, so it falls with each collection. For loans paid out, when nothing is late or paid ahead, the
    /// dashboard's figure is the Difference here.</para>
    /// </summary>
    private async Task<SummaryLoans> LoansAsync(Guid[] loanFunds, DateOnly from, DateOnly to, CancellationToken ct)
    {
        decimal required = await db.LoanInstallments.AsNoTracking().ApplyFundScope(db, fundContext)
            .Where(i => i.DueDate >= from && i.DueDate <= to)
            .Join(
                db.Loans.ApplyFundScope(fundContext).Where(l => loanFunds.Contains(l.FundId)
                    && (l.Status == LoanStatus.Active || l.Status == LoanStatus.Paid || l.Status == LoanStatus.WrittenOff)),
                i => i.LoanId, l => l.Id,
                (i, l) => (l.Status == LoanStatus.WrittenOff ? i.PaidAmount : i.Amount)
                    - (db.LoanAllocations.Where(a => a.InstallmentId == i.Id && a.IsOpening && !a.IsReversed).Sum(a => (decimal?)a.Amount) ?? 0m))
            .SumAsync(x => (decimal?)x, ct) ?? 0m;
        decimal collected = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
            .Where(t => t.LoanId != null && loanFunds.Contains(t.FundId) && t.Type == TransactionType.Income
                && t.Status == TransactionStatus.Approved && t.ReversedByTransactionId == null && t.Date >= from && t.Date <= to)
            .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;
        return new SummaryLoans(required, collected, required - collected);
    }
}
