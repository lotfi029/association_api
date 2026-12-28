using Finance.Contracts;
using Finance.Domain.Accounts;
using Finance.Domain.Contacts;
using Finance.Domain.Entries;
using Finance.Domain.Funds;
using Finance.Domain.Loans;
using Finance.Domain.Parties;
using Finance.Domain.Reconciliations;
using Finance.Domain.Transactions;

namespace Finance.Infrastructure.Access;

/// <summary>
/// D-FIN-19: one overload per fund-scoped set, the <c>KitchenScopeExtensions</c> shape. A caller with
/// <c>Finance.Funds.AllFunds</c> sees everything; anyone else sees only the funds they have a <c>fin.FundAccess</c> row for
/// - and a caller with neither sees nothing (no self fallback). A transfer is visible when either side's fund is in scope
/// (plan §4); approving one needs both, which <c>TransactionApproval</c> checks separately.
/// <para>
/// An account holds money of any fund, so it belongs to none: whoever works in at least one fund sees every account with its full
/// balance, and only their own funds' documents on it. A count or a bank check is of the whole account, so it is all funds' work.
/// </para>
/// <para>
/// AMS0002 watches <c>FinancialAccount</c>, <c>FinancialTransaction</c>, <c>MoneyLedgerEntry</c>, <c>Sponsorship</c> and
/// <c>Reconciliation</c>: a method that reads one of them must call <c>ApplyFundScope</c> or
/// <c>FundScopeGuard.EnsureFundInScopeAsync</c>. Child tables (installments, allocations, history, cash-count lines, cleared
/// items) are read only through a parent that was scoped this way.
/// </para>
/// </summary>
internal static class FundScopeExtensions
{
    public static IQueryable<Fund> ApplyFundScope(this IQueryable<Fund> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(f => fundContext.AccessibleFundIds.Contains(f.Id));

    public static IQueryable<FinancialAccount> ApplyFundScope(this IQueryable<FinancialAccount> query, IFundContext fundContext) =>
        fundContext.HasAllFunds || fundContext.AccessibleFundIds.Count > 0 ? query : query.Where(_ => false);

    public static IQueryable<FinancialTransaction> ApplyFundScope(this IQueryable<FinancialTransaction> query, IFundContext fundContext) =>
        fundContext.HasAllFunds
            ? query
            : query.Where(t => fundContext.AccessibleFundIds.Contains(t.FundId)
                || t.ToFundId != null && fundContext.AccessibleFundIds.Contains(t.ToFundId.Value));

    public static IQueryable<MoneyLedgerEntry> ApplyFundScope(this IQueryable<MoneyLedgerEntry> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(e => fundContext.AccessibleFundIds.Contains(e.FundId));

    public static IQueryable<Reconciliation> ApplyFundScope(this IQueryable<Reconciliation> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(_ => false);

    /// <summary>A read of one family's or one sponsor's money: org-wide with every amount hidden for a caller without
    /// Finance.Transactions.View, who has no fund access rows. <paramref name="scoped"/> is only ever <c>MoneyView.Money</c>.</summary>
    public static IQueryable<FinancialTransaction> ApplyFundScope(this IQueryable<FinancialTransaction> query, IFundContext fundContext, bool scoped) =>
        scoped ? query.ApplyFundScope(fundContext) : query;

    // ---------------- rev. 2 ----------------
    // Loans, entries, assets and payroll lines carry their own FundId. The child sets (installments, allocations, write-offs, contacts,
    // depreciation rows) and a payroll posting (its funds are its lines' funds) are scoped through their parent: each
    // overload calls the parent's ApplyFundScope itself, so AMS0002 sees a gate in the same method and needs no pragma.
    public static IQueryable<Loan> ApplyFundScope(this IQueryable<Loan> query, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(l => fundContext.AccessibleFundIds.Contains(l.FundId));

    public static IQueryable<LoanInstallment> ApplyFundScope(this IQueryable<LoanInstallment> query, FinanceDbContext db, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(i => db.Loans.ApplyFundScope(fundContext).Any(l => l.Id == i.LoanId));

    public static IQueryable<LoanAllocation> ApplyFundScope(this IQueryable<LoanAllocation> query, FinanceDbContext db, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(a => db.Loans.ApplyFundScope(fundContext).Any(l => l.Id == a.LoanId));

    public static IQueryable<LoanWriteOff> ApplyFundScope(this IQueryable<LoanWriteOff> query, FinanceDbContext db, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(w => db.Loans.ApplyFundScope(fundContext).Any(l => l.Id == w.LoanId));

    public static IQueryable<ContactLog> ApplyFundScope(this IQueryable<ContactLog> query, FinanceDbContext db, IFundContext fundContext) =>
        fundContext.HasAllFunds ? query : query.Where(c => c.LoanId != null && db.Loans.ApplyFundScope(fundContext).Any(l => l.Id == c.LoanId));

}
